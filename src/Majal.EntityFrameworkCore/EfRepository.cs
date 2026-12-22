using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace Majal;

/// <summary>
/// Keeps EF Core and immutable aggregates apart: EF Core tracks the mutable row, the application gets snapshots, and
/// saving copies a snapshot onto the row it came from. EF Core then updates only the columns that changed, also when the
/// aggregate is now of another state type.
/// </summary>
internal sealed class EfRepository<TAggregate, TId, TRow>(MajalDbContext db, DomainEvents events) : IRepository<TAggregate, TId, TRow>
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

    public async Task<TAggregate?> FindAsync(Expression<Func<TRow, bool>> where, CancellationToken cancellationToken = default) =>
        await db.Set<TRow>().Where(where).SingleOrDefaultAsync(cancellationToken) is { } row ? CurrentOf(IdOf(row), row) : null;

    public async Task<IReadOnlyList<TAggregate>> ListAsync(Expression<Func<TRow, bool>> where, int limit, CancellationToken cancellationToken = default)
    {
        var rows = await db.Set<TRow>().Where(where).OrderBy(r => EF.Property<TId>(r, "Id")).Take(limit).ToListAsync(cancellationToken);
        return [.. rows.Select(row => CurrentOf(IdOf(row), row))];
    }

    public Decision<TState> Save<TState>(Decision<TState> decision)
        where TState : class, TAggregate
    {
        if (!decision.IsAccepted(out var next, out var refusal)) return refusal;

        var tracked = TrackedOf(next);
        // Before anything is written: a caller could go on and commit after a refusal.
        if (!IsInScope(next, tracked?.Row)) return OutOfScope;

        var row = tracked?.Row ?? TAggregate.NewRow();
        if (tracked is null)
        {
            // The key has to be there before EF Core starts to track the row.
            TAggregate.Write(next, row, 1);
            db.Add(row);
        }

        // One step per commit, however often it saves: EF Core knows the version the database has.
        var entry = db.Entry(row);
        var version = entry.State == EntityState.Added ? 1 : entry.Property<long>(nameof(IRow.Version)).OriginalValue + 1;
        TAggregate.Write(next, row, version);
        var saved = (TState)TAggregate.Continue(next, version, new Lineage());
        _tracked[next.Id] = new Tracked(row, saved);
        foreach (var domainEvent in ((Accepted<TState>)decision.Value!).Events) events.Add(domainEvent);
        return new Accepted<TState>(saved, []);
    }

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
        catch (DbUpdateConcurrencyException)
        {
            return SliceContext.Changed;
        }
    }
}
