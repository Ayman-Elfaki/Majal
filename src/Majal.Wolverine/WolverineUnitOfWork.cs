using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.Persistence.Durability;
using Wolverine.RDBMS;
using Wolverine.RDBMS.Deduplication;
using Wolverine.Runtime;

namespace Majal;

/// <summary>The work that the slice of this scope asks for, and the message it handles.</summary>
internal sealed class WolverineOutbox(ILogger<WolverineOutbox> logger) : IOutbox
{
    /// <summary>Lets a test break the moment after the commit.</summary>
    internal static readonly AsyncLocal<Action?> BeforeFlush = new();

    private readonly List<BackgroundWork> _pending = [];

    /// <summary>The message that started this slice, if one did.</summary>
    public MessageContext? Handling { get; set; }

    public IReadOnlyList<BackgroundWork> Pending => _pending;

    /// <summary>What the commit has stored but nobody runs yet.</summary>
    public StoredMessages? Stored { get; set; }

    public void Add(BackgroundWork work) => _pending.Add(work);

    public async Task PublishAsync()
    {
        _pending.Clear();
        if (Stored is not { } stored) return;
        Stored = null;
        try
        {
            BeforeFlush.Value?.Invoke();
            await stored.Context.FlushOutgoingMessagesAsync();
        }
        catch (Exception exception)
        {
            // The messages belong to this instance, so nobody else would look at them while it lives.
            logger.LogError(exception, "Stored background work could not be started; it is left for the next look at the database");
            await stored.ReleaseAsync(logger);
        }
    }
}

/// <summary>
/// Saves the changes together with the messages they cause and with the end of the message they answer, in one transaction.
/// </summary>
internal sealed class WolverineUnitOfWork(MajalDbContext db, WolverineOutbox outbox, SliceRun run, IWolverineRuntime runtime) : IUnitOfWork
{
    private static readonly Refused AlreadyDone = new("already_done", "This was done before, by another instance or an earlier attempt.", RefusalKind.Conflict);

    public async Task<Refused?> CommitAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            // A handler may commit in between; the messages go with the last commit.
            if (!run.IsFinishing || (outbox.Handling is null && outbox.Pending.Count == 0))
            {
                await db.SaveChangesAsync(cancellationToken);
                return null;
            }

            if (db.Database.CurrentTransaction is not null)
                throw new InvalidOperationException("A transaction is still open, so the changes could not be stored together with the work for the background. Finish it in the handler.");
            var stored = await db.Database.CreateExecutionStrategy().ExecuteAsync(CommitOnceAsync, cancellationToken);
            db.ChangeTracker.AcceptAllChanges();
            if (outbox.Handling?.Envelope is { WasPersistedInInbox: true } envelope) envelope.Status = EnvelopeStatus.Handled;
            outbox.Stored = stored;
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return SliceContext.Changed;
        }
        catch (DuplicateIncomingEnvelopeException)
        {
            return AlreadyDone;
        }
    }

    /// <summary>One attempt; the database may ask for another when the connection breaks.</summary>
    private async Task<StoredMessages> CommitOnceAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var stored = new StoredMessages(new MessageContext(runtime), transaction.GetDbTransaction());
        if (outbox.Handling?.Envelope is { } envelope) await stored.FinishAsync(envelope, cancellationToken);
        await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, cancellationToken);
        await stored.Context.EnlistInOutboxAsync(stored);
        foreach (var work in outbox.Pending)
        {
            // Wolverine runs what is due at once without another look at the database.
            await stored.Context.PublishAsync(FeatureMessage.Of(work), work.DueAt is { } at && at > DateTimeOffset.UtcNow ? new DeliveryOptions { ScheduledTime = NextSecond(at) } : null);
        }

        // A caller who leaves now must not hide from us that it worked: the messages would wait until this instance stops.
        await transaction.CommitAsync(CancellationToken.None);
        return stored;
    }

    /// <summary>On SQLite Wolverine ignores fractions of a second, so work could run before its time.</summary>
    private static DateTimeOffset NextSecond(DateTimeOffset at) => at.AddTicks((TimeSpan.TicksPerSecond - at.Ticks % TimeSpan.TicksPerSecond) % TimeSpan.TicksPerSecond);
}

/// <summary>Writes messages through the transaction of the unit of work.</summary>
internal sealed class StoredMessages(MessageContext context, DbTransaction transaction) : IEnvelopeTransaction
{
    private readonly List<Envelope> _due = [];

    private readonly IMessageDatabase _database = context.TryFindMessageDatabase(out var database)
        ? database!
        : throw new InvalidOperationException("Wolverine has no database to store messages in. Name it in UseWolverine, like o.PersistMessagesWithPostgresql(connection).");

    public MessageContext Context => context;

    /// <exception cref="DuplicateIncomingEnvelopeException">The message, or this occurrence of a schedule, is done already.</exception>
    public async Task FinishAsync(Envelope envelope, CancellationToken cancellationToken)
    {
        var (connection, durability) = (transaction.Connection!, context.Runtime.Options.Durability);
        var now = DateTimeOffset.UtcNow;
        if (envelope.DeduplicationId is { } occurrence && _database.Deduplication is ITransactionalDeduplicationStore claims
            && !await claims.TryClaimAsync(connection, transaction, occurrence, now + durability.DeduplicationWindow, cancellationToken))
        {
            throw new DuplicateIncomingEnvelopeException(envelope);
        }

        if (envelope.WasPersistedInInbox)
            await _database.MarkIncomingEnvelopeAsHandledInTransactionAsync(connection, transaction, envelope, now + durability.KeepAfterMessageHandling, cancellationToken);
    }

    /// <summary>Gives the messages back, so that whoever looks at the database next runs them.</summary>
    public async Task ReleaseAsync(ILogger logger)
    {
        foreach (var envelope in _due)
        {
            try
            {
                envelope.ScheduledTime = DateTimeOffset.UtcNow;
                await _database.Inbox.RescheduleExistingEnvelopeForRetryAsync(envelope);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Background work {Id} for {Feature} waits until this instance stops", envelope.Id, envelope.MessageType);
            }
        }
    }

    public Task PersistOutgoingAsync(Envelope envelope) => PersistOutgoingAsync([envelope]);

    public Task PersistOutgoingAsync(Envelope[] envelopes) => envelopes.Length == 0 ? Task.CompletedTask : _database.StoreOutgoingAsync(transaction, envelopes);

    public Task PersistIncomingAsync(Envelope envelope)
    {
        if (envelope.Status == EnvelopeStatus.Incoming) _due.Add(envelope);
        return _database.StoreIncomingAsync(transaction, [envelope]);
    }

    public ValueTask RollbackAsync() => ValueTask.CompletedTask;

    public Task<bool> TryMakeEagerIdempotencyCheckAsync(Envelope envelope, DurabilitySettings settings, CancellationToken cancellation) => Task.FromResult(true);
}
