using Microsoft.EntityFrameworkCore;

namespace Majal;

/// <summary>
/// Keeps EF Core and immutable aggregates apart: EF Core tracks the mutable row, the application gets snapshots, and
/// saving copies a snapshot onto the row it came from. EF Core then updates only the columns that changed, also when the
/// aggregate is now of another state type.
/// </summary>
internal sealed class EfRepository<TAggregate, TId, TRow>(MajalDbContext db, IEventOutbox events) : IRepository<TAggregate, TId>
    where TAggregate : class, IAggregate<TAggregate, TId, TRow>
    where TId : notnull
    where TRow : class, IRow
{
    private readonly Dictionary<TId, Tracked> _tracked = [];

    public async Task<TAggregate?> FindAsync(TId id, CancellationToken cancellationToken = default)
    {
        if (_tracked.TryGetValue(id, out var tracked)) return tracked.Current;
        if (await db.Set<TRow>().FindAsync([id], cancellationToken) is not { } row) return null;
        var current = TAggregate.Read(row, new Lineage());
        _tracked.Add(id, new Tracked(row, current));
        return current;
    }

    public Decision<TState> Save<TState>(Decision<TState> decision)
        where TState : class, TAggregate
    {
        if (!decision.IsAccepted(out var next, out var refusal)) return refusal;

        var tracked = TrackedOf(next);
        // One step per commit, however often it saves: EF Core knows the version the database has.
        var entry = db.Entry(tracked.Row);
        var version = entry.State == EntityState.Added ? 1 : entry.Property<long>(nameof(IRow.Version)).OriginalValue + 1;
        TAggregate.Write(next, tracked.Row, version);
        var saved = (TState)TAggregate.Continue(next, version, new Lineage());
        _tracked[next.Id] = tracked with { Current = saved };
        foreach (var domainEvent in ((Accepted<TState>)decision.Value!).Events) events.Add(domainEvent);
        return new Accepted<TState>(saved, []);
    }

    private Tracked TrackedOf(TAggregate next)
    {
        var lineage = TAggregate.LineageOf(next);
        if (_tracked.TryGetValue(next.Id, out var tracked))
        {
            return lineage is not null && ReferenceEquals(lineage, TAggregate.LineageOf(tracked.Current))
                ? tracked
                : throw new StaleSnapshotException(TAggregate.Name, next.Id);
        }

        if (lineage is not null)
        {
            throw new InvalidOperationException($"The {TAggregate.Name} {next.Id} was loaded in another unit of work; load it in this one.");
        }

        var row = TAggregate.NewRow();
        // The key has to be there before EF Core starts to track the row.
        TAggregate.Write(next, row, 1);
        db.Add(row);
        return new Tracked(row, next);
    }

    private sealed record Tracked(TRow Row, TAggregate Current);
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
        catch (DbUpdateConcurrencyException)
        {
            return SliceContext.Changed;
        }
    }
}
