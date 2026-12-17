namespace Majal;

#nullable enable

/// <summary>
/// Runs the actions queued with <c>AfterCommit</c> (<see cref="MajalAfterCommitExtensions"/>) once the context's changes are
/// committed: right after the next successful save, or, inside an explicit transaction, when it commits. A failed
/// save, a rollback or a failed commit drops them. A failing action is logged and does not fail the save, which is
/// already committed; the remaining actions still run.
/// </summary>
public sealed class MajalAfterCommitInterceptor
    : global::Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor,
      global::Microsoft.EntityFrameworkCore.Diagnostics.IDbTransactionInterceptor
{
    private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<global::Microsoft.EntityFrameworkCore.DbContext, Queue> Queues = new();

    /// <inheritdoc />
    public override int SavedChanges(global::Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesCompletedEventData eventData, int result)
    {
        if (eventData.Context?.Database.CurrentTransaction is null)
            RunAsync(eventData.Context, global::System.Threading.CancellationToken.None).GetAwaiter().GetResult();
        return result;
    }

    /// <inheritdoc />
    public override async global::System.Threading.Tasks.ValueTask<int> SavedChangesAsync(
        global::Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesCompletedEventData eventData,
        int result,
        global::System.Threading.CancellationToken cancellationToken = default)
    {
        if (eventData.Context?.Database.CurrentTransaction is null)
            await RunAsync(eventData.Context, cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <inheritdoc />
    public override void SaveChangesFailed(global::Microsoft.EntityFrameworkCore.Diagnostics.DbContextErrorEventData eventData) =>
        DropUnlessInTransaction(eventData.Context);

    /// <inheritdoc />
    public override global::System.Threading.Tasks.Task SaveChangesFailedAsync(
        global::Microsoft.EntityFrameworkCore.Diagnostics.DbContextErrorEventData eventData,
        global::System.Threading.CancellationToken cancellationToken = default)
    {
        DropUnlessInTransaction(eventData.Context);
        return global::System.Threading.Tasks.Task.CompletedTask;
    }

    /// <inheritdoc />
    public void TransactionCommitted(global::System.Data.Common.DbTransaction transaction, global::Microsoft.EntityFrameworkCore.Diagnostics.TransactionEndEventData eventData) =>
        RunAsync(eventData.Context, transaction, global::System.Threading.CancellationToken.None).GetAwaiter().GetResult();

    /// <inheritdoc />
    public global::System.Threading.Tasks.Task TransactionCommittedAsync(
        global::System.Data.Common.DbTransaction transaction,
        global::Microsoft.EntityFrameworkCore.Diagnostics.TransactionEndEventData eventData,
        global::System.Threading.CancellationToken cancellationToken = default) =>
        RunAsync(eventData.Context, transaction, cancellationToken);

    /// <inheritdoc />
    public void TransactionRolledBack(global::System.Data.Common.DbTransaction transaction, global::Microsoft.EntityFrameworkCore.Diagnostics.TransactionEndEventData eventData) =>
        Drop(eventData.Context);

    /// <inheritdoc />
    public global::System.Threading.Tasks.Task TransactionRolledBackAsync(
        global::System.Data.Common.DbTransaction transaction,
        global::Microsoft.EntityFrameworkCore.Diagnostics.TransactionEndEventData eventData,
        global::System.Threading.CancellationToken cancellationToken = default)
    {
        Drop(eventData.Context);
        return global::System.Threading.Tasks.Task.CompletedTask;
    }

    /// <inheritdoc />
    public void TransactionFailed(global::System.Data.Common.DbTransaction transaction, global::Microsoft.EntityFrameworkCore.Diagnostics.TransactionErrorEventData eventData) =>
        Drop(eventData.Context);

    /// <inheritdoc />
    public global::System.Threading.Tasks.Task TransactionFailedAsync(
        global::System.Data.Common.DbTransaction transaction,
        global::Microsoft.EntityFrameworkCore.Diagnostics.TransactionErrorEventData eventData,
        global::System.Threading.CancellationToken cancellationToken = default)
    {
        Drop(eventData.Context);
        return global::System.Threading.Tasks.Task.CompletedTask;
    }

    internal static void Enqueue(
        global::Microsoft.EntityFrameworkCore.DbContext context,
        global::System.Func<global::System.Threading.CancellationToken, global::System.Threading.Tasks.Task> action)
    {
        var queue = Queues.GetValue(context, static _ => new Queue());
        var currentTx = ActiveTransaction(context);
        lock (queue)
        {
            // A pooled context is reused under a new lease, or a previous explicit transaction was disposed without
            // committing/rolling back; discard stale queued actions.
            if (queue.Lease != context.ContextId.Lease ||
                (queue.Transaction is not null && !Matches(queue.Transaction, currentTx)))
            {
                queue.Actions.Clear();
                queue.Transaction = null;
            }

            queue.Lease = context.ContextId.Lease;
            if (currentTx is not null) queue.Transaction = new global::System.WeakReference<global::System.Data.Common.DbTransaction>(currentTx);
            queue.Actions.Add(action);
        }
    }

    private static global::System.Collections.Generic.List<global::System.Func<global::System.Threading.CancellationToken, global::System.Threading.Tasks.Task>> Take(
        global::Microsoft.EntityFrameworkCore.DbContext? context,
        global::System.Data.Common.DbTransaction? committedTransaction = null)
    {
        if (context is null || !Queues.TryGetValue(context, out var queue)) return [];

        var activeTx = committedTransaction ?? ActiveTransaction(context);
        lock (queue)
        {
            if (queue.Lease != context.ContextId.Lease ||
                queue.Actions.Count == 0 ||
                (queue.Transaction is not null && !Matches(queue.Transaction, activeTx)))
            {
                queue.Actions.Clear();
                queue.Transaction = null;
                return [];
            }

            var actions = new global::System.Collections.Generic.List<global::System.Func<global::System.Threading.CancellationToken, global::System.Threading.Tasks.Task>>(queue.Actions);
            queue.Actions.Clear();
            queue.Transaction = null;
            return actions;
        }
    }

    private static void Drop(global::Microsoft.EntityFrameworkCore.DbContext? context)
    {
        if (context is null || !Queues.TryGetValue(context, out var queue)) return;
        lock (queue)
        {
            queue.Actions.Clear();
            queue.Transaction = null;
        }
    }

    // A save inside an explicit transaction can fail and be retried before the commit; keep the actions for the commit
    // unless the transaction ends without one.
    private static void DropUnlessInTransaction(global::Microsoft.EntityFrameworkCore.DbContext? context)
    {
        if (context?.Database.CurrentTransaction is null) Drop(context);
    }

    private static async global::System.Threading.Tasks.Task RunAsync(
        global::Microsoft.EntityFrameworkCore.DbContext? context,
        global::System.Threading.CancellationToken cancellationToken) =>
        await RunAsync(context, null, cancellationToken).ConfigureAwait(false);

    private static async global::System.Threading.Tasks.Task RunAsync(
        global::Microsoft.EntityFrameworkCore.DbContext? context,
        global::System.Data.Common.DbTransaction? committedTransaction,
        global::System.Threading.CancellationToken cancellationToken)
    {
        // An action may queue more work (or save again); run until nothing is left.
        for (var actions = Take(context, committedTransaction); actions.Count > 0; actions = Take(context))
        {
            foreach (var action in actions)
            {
                try
                {
                    await action(cancellationToken).ConfigureAwait(false);
                }
                catch (global::System.Exception exception) when (exception is not global::System.OperationCanceledException)
                {
                    Log(context!, exception);
                }
            }
        }
    }

    private static global::System.Data.Common.DbTransaction? ActiveTransaction(global::Microsoft.EntityFrameworkCore.DbContext context)
    {
        var current = context.Database.CurrentTransaction;
        return current is null
            ? null
            : global::Microsoft.EntityFrameworkCore.Storage.DbContextTransactionExtensions.GetDbTransaction(current);
    }

    private static bool Matches(
        global::System.WeakReference<global::System.Data.Common.DbTransaction> reference,
        global::System.Data.Common.DbTransaction? current) =>
        current is not null && reference.TryGetTarget(out var target) && ReferenceEquals(target, current);

    private static void Log(global::Microsoft.EntityFrameworkCore.DbContext context, global::System.Exception exception)
    {
        var loggers = (global::Microsoft.Extensions.Logging.ILoggerFactory?)
            ((global::Microsoft.EntityFrameworkCore.Infrastructure.IInfrastructure<global::System.IServiceProvider>)context)
            .Instance.GetService(typeof(global::Microsoft.Extensions.Logging.ILoggerFactory));
        if (loggers is null) return;
        var logger = global::Microsoft.Extensions.Logging.LoggerFactoryExtensions.CreateLogger<MajalAfterCommitInterceptor>(loggers);
        global::Microsoft.Extensions.Logging.LoggerExtensions.LogError(logger, exception,
            "An after-commit action failed; the changes it followed are already committed.");
    }

    private sealed class Queue
    {
        public int Lease { get; set; }
        public global::System.WeakReference<global::System.Data.Common.DbTransaction>? Transaction { get; set; }
        public global::System.Collections.Generic.List<global::System.Func<global::System.Threading.CancellationToken, global::System.Threading.Tasks.Task>> Actions { get; } = new();
    }
}

/// <summary>Queues work to run once a context's changes are committed.</summary>
public static class MajalAfterCommitExtensions
{
    /// <summary>
    /// Runs <paramref name="action"/> once <paramref name="context"/>'s changes are committed: after the next successful
    /// save, or after the explicit transaction around it commits. Use it for anything that must not happen for data that
    /// is never written, such as publishing domain events, sending an email or calling another system. A failed save
    /// or a rollback drops it; a failing action is logged and does not fail the save. Needs
    /// <see cref="MajalEfCoreExtensions.AddMajalInterceptors"/> (which <c>MajalDbContext</c> calls).
    /// </summary>
    /// <exception cref="global::System.InvalidOperationException">The context does not have Majal's interceptors.</exception>
    public static void AfterCommit(
        this global::Microsoft.EntityFrameworkCore.DbContext context,
        global::System.Func<global::System.Threading.CancellationToken, global::System.Threading.Tasks.Task> action)
    {
        if (context is null) throw new global::System.ArgumentNullException(nameof(context));
        if (action is null) throw new global::System.ArgumentNullException(nameof(action));

        var options = (global::Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptions?)
            ((global::Microsoft.EntityFrameworkCore.Infrastructure.IInfrastructure<global::System.IServiceProvider>)context)
            .Instance.GetService(typeof(global::Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptions));
        var interceptors = options?.FindExtension<global::Microsoft.EntityFrameworkCore.Infrastructure.CoreOptionsExtension>()?.Interceptors;
        if (interceptors is null || !global::System.Linq.Enumerable.Any(interceptors, i => i is MajalAfterCommitInterceptor))
            throw new global::System.InvalidOperationException(
                $"{context.GetType().Name} has no MajalAfterCommitInterceptor, so the action would never run. Derive it from " +
                "MajalDbContext or call AddMajalInterceptors in its options.");

        MajalAfterCommitInterceptor.Enqueue(context, action);
    }

    /// <inheritdoc cref="AfterCommit(global::Microsoft.EntityFrameworkCore.DbContext, global::System.Func{global::System.Threading.CancellationToken, global::System.Threading.Tasks.Task})"/>
    public static void AfterCommit(this global::Microsoft.EntityFrameworkCore.DbContext context, global::System.Action action)
    {
        if (action is null) throw new global::System.ArgumentNullException(nameof(action));

        context.AfterCommit(_ =>
        {
            action();
            return global::System.Threading.Tasks.Task.CompletedTask;
        });
    }
}