using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Majal;

/// <summary>
/// Keeps EF Core and immutable aggregates apart: EF Core tracks the mutable row, the application gets snapshots, and
/// saving copies a snapshot onto the row it came from. EF Core then updates only the columns that changed, also when the
/// aggregate is now of another state type.
/// </summary>
internal sealed class EfRepository<TAggregate, TId, TRow>(MajalDbContext db, DomainEvents events, WorkflowTimers timers, TimeProvider clock) : IRepository<TAggregate, TId, TRow>
    where TAggregate : class, IAggregate<TAggregate, TId, TRow>
    where TId : notnull
    where TRow : class, IRow
{
    private static readonly IReadOnlyList<IScopeKey> ScopeKeys = KeyShape.Read();

    private static readonly Refused OutOfScope = new($"{TAggregate.Name}_out_of_scope", $"You may not change this {TAggregate.Name.Replace('_', ' ')}.", RefusalKind.Forbidden);

    private readonly Dictionary<TId, Tracked> _tracked = [];

    public async Task<TAggregate?> FindAsync(TId id, CancellationToken cancellationToken = default)
    {
        if (_tracked.TryGetValue(id, out var tracked)) return tracked.Current;
        // An aggregate asked for by its id is found in any state; the feature decides what a hidden one means.
        var row = await db.Set<TRow>().IncludeHidden().FirstOrDefaultAsync(r => EF.Property<TId>(r, "Id").Equals(id), cancellationToken);
        return row is null ? null : CurrentOf(id, row);
    }

    public async Task<TAggregate?> FindAsync(ISpecification<TRow> specification, bool includeHidden, CancellationToken cancellationToken = default) =>
        await Matching(specification, includeHidden).Take(2).ToListAsync(cancellationToken) switch
        {
            [] => null,
            [var row] => CurrentOf(IdOf(row), row),
            _ => throw new InvalidOperationException($"The specification has to mean one {TAggregate.Name}, but several match."),
        };

    public async Task<IReadOnlyList<TAggregate>> ListAsync(ISpecification<TRow> specification, int limit, bool includeHidden, CancellationToken cancellationToken = default)
    {
        var rows = await Matching(specification, includeHidden).Take(limit).ToListAsync(cancellationToken);
        return [.. rows.Select(row => CurrentOf(IdOf(row), row))];
    }

    private IQueryable<TRow> Matching(ISpecification<TRow> specification, bool includeHidden)
    {
        var rows = db.Set<TRow>().AsQueryable();
        return (includeHidden ? rows.IncludeHidden() : rows).Where(specification).OrderBy(r => EF.Property<TId>(r, "Id"));
    }

    public Decision<TState> Save<TState>(Decision<TState> decision)
        where TState : class, TAggregate
    {
        if (!decision.IsAccepted(out var next, out var refusal)) return refusal;

        if (TAggregate.HasDeadline) next = (TState)TAggregate.WithDeadline(next, DeadlineOf(next));
        var tracked = TrackedOf(next);
        // Before anything is written: a caller could go on and commit after a refusal.
        if (!IsInScope(next, tracked?.Row)) return OutOfScope;

        var row = tracked?.Row ?? TAggregate.NewRow();
        if (tracked is null)
        {
            // The key has to be there before EF Core starts to track the row.
            TAggregate.Write(next, row, 1);
            db.Add(row);
            db.Added(TAggregate.Name, row, ct => db.Set<TRow>().IgnoreQueryFilters().AnyAsync(r => EF.Property<TId>(r, "Id").Equals(next.Id), ct));
        }

        // One step per commit, however often it saves: EF Core knows the version the database has.
        var entry = db.Entry(row);
        var version = entry.State == EntityState.Added ? 1 : entry.Property<long>(nameof(IRow.Version)).OriginalValue + 1;
        TAggregate.Write(next, row, version);
        if (TAggregate.HasDeadline) SetTimer(next, entry);
        var saved = (TState)TAggregate.Continue(next, version, new Lineage());
        _tracked[next.Id] = new Tracked(row, saved);
        foreach (var domainEvent in ((Accepted<TState>)decision.Value!).Events) events.Add(domainEvent);
        return new Accepted<TState>(saved, []);
    }

    /// <summary>
    /// Until when it may stay as it is. A duration counts from the change that brought it into its state: later ones carry the
    /// deadline on, and another state starts without one.
    /// </summary>
    private DateTimeOffset? DeadlineOf(TAggregate next)
    {
        var deadline = TAggregate.WaitOf(next) switch
        {
            { For: { } duration } => TAggregate.DeadlineOf(next) ?? clock.GetUtcNow() + duration,
            { Until: var moment } => moment,
            null => null,
        };
        // It has to compare equal after a round trip, and databases differ in how exact they are.
        return deadline is { } exact ? DateTimeOffset.FromUnixTimeMilliseconds(exact.ToUnixTimeMilliseconds()) : null;
    }

    private void SetTimer(TAggregate next, EntityEntry<TRow> entry)
    {
        if (TAggregate.DeadlineOf(next) is not { } deadline) timers.Remove(typeof(TAggregate), next.Id);
        else if (entry.State == EntityState.Added || entry.Property<DateTimeOffset?>(Deadline).OriginalValue != deadline || timers.NeedsOne(typeof(TAggregate), next.Id))
            timers.Set(typeof(TAggregate), next.Id, new WorkflowTimeout<TAggregate, TId>(next.Id, deadline), next.GetType());
    }

    private const string Deadline = "Deadline";

    private TId IdOf(TRow row) => (TId)db.Entry(row).Property("Id").CurrentValue!;

    private TAggregate CurrentOf(TId id, TRow row)
    {
        if (_tracked.TryGetValue(id, out var tracked)) return tracked.Current;
        var current = TAggregate.Read(row, new Lineage());
        _tracked.Add(id, new Tracked(row, current));
        return current;
    }

    /// <summary>What it was loaded as; nothing for a new aggregate.</summary>
    private Tracked? TrackedOf(TAggregate next)
    {
        var lineage = TAggregate.LineageOf(next);
        if (_tracked.TryGetValue(next.Id, out var tracked))
        {
            return lineage is not null && ReferenceEquals(lineage, TAggregate.LineageOf(tracked.Current))
                ? tracked
                : throw new StaleSnapshotException(TAggregate.Name, next.Id);
        }

        return lineage is null
            ? null
            : throw new InvalidOperationException($"The {TAggregate.Name} {next.Id} was loaded in another unit of work; load it in this one.");
    }

    /// <summary>The caller must be allowed both what the aggregate was and what it becomes.</summary>
    private bool IsInScope(TAggregate next, TRow? current)
    {
        if (ScopeKeys.Count == 0) return true;
        var written = TAggregate.NewRow();
        TAggregate.Write(next, written, 0);
        return ScopeKeys.All(key => key.Allows(db, ValueOf(key, written)) && (current is null || key.Allows(db, ValueOf(key, current))));

        static object? ValueOf(IScopeKey key, TRow row) => typeof(TRow).GetProperty(key.Property)!.GetValue(row);
    }

    private sealed record Tracked(TRow Row, TAggregate Current);

    private sealed class KeyShape : IRowShape
    {
        private readonly List<IScopeKey> _keys = [];

        public static List<IScopeKey> Read()
        {
            var shape = new KeyShape();
            TAggregate.Describe(shape);
            return shape._keys;
        }

        void IRowShape.ScopeKey<TKey>(string property) => _keys.Add(new ScopeKey<TKey>(property));
    }
}

internal sealed class EfUnitOfWork(MajalDbContext db) : IUnitOfWork
{
    public async Task<Refused?> CommitAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException exception)
        {
            if (await db.RefusalOfAsync(exception, cancellationToken) is { } refusal) return refusal;
            throw;
        }
    }
}
