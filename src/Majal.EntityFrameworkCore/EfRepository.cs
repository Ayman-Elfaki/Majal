using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Majal;

/// <summary>
/// Keeps EF Core and immutable aggregates apart: EF Core tracks the mutable row, the application gets snapshots, and
/// saving copies a snapshot onto the row it came from. EF Core then updates only the columns that changed, also when the
/// aggregate is now of another state type.
/// </summary>
internal sealed class EfRepository<TAggregate, TId, TRow>(MajalDbContext db, DomainEvents events, WorkflowTimers timers, TimeProvider clock)
    : IFindById<TAggregate, TId>, IFindBySpecification<TAggregate, TRow>
    where TAggregate : class, IAggregate<TAggregate, TId, TRow>
    where TId : notnull
    where TRow : class, IRow
{
    private static readonly IReadOnlyList<IScopeKey> ScopeKeys = KeyShape.Read();

    private static readonly Refused OutOfScope = new($"{TAggregate.Name}_out_of_scope", $"You may not change this {TAggregate.Name.Replace('_', ' ')}.", RefusalKind.Forbidden);

    private readonly Dictionary<TId, Tracked> _tracked = [];

    public string Name => TAggregate.Name;

    public async Task<TAggregate?> FindByIdAsync(TId id, CancellationToken cancellationToken)
    {
        if (_tracked.TryGetValue(id, out var tracked)) return tracked.Current;
        // An aggregate asked for by its id is found in any state; the feature decides what a hidden one means.
        var row = await db.Set<TRow>().IncludeHidden().FirstOrDefaultAsync(r => EF.Property<TId>(r, "Id").Equals(id), cancellationToken);
        return row is null ? null : CurrentOf(id, row);
    }

    public async Task<TAggregate?> FindOnlyAsync(ISpecification<TRow> specification, bool includeHidden, CancellationToken cancellationToken) =>
        await MatchingAsync(specification, 2, includeHidden, cancellationToken) switch
        {
            [] => null,
            [var row] => CurrentOf(IdOf(row), row),
            _ => throw new InvalidOperationException($"{NameOf(specification)} has to mean one {TAggregate.Name}, but several match."),
        };

    public async Task<Batch<TAggregate>> FindFirstAsync(ISpecification<TRow> specification, int limit, bool includeHidden, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        // One more than asked for, to know whether there are more.
        var rows = await MatchingAsync(specification, limit == int.MaxValue ? limit : limit + 1, includeHidden, cancellationToken);
        return new Batch<TAggregate>([.. rows.Take(limit).Select(row => CurrentOf(IdOf(row), row))], rows.Count > limit);
    }

    /// <summary>
    /// The oldest rows that match. The database answers for those that it has as they are; the ones that this unit of work has
    /// changed or added are checked here, as it does not know of that yet.
    /// </summary>
    private async Task<List<TRow>> MatchingAsync(ISpecification<TRow> specification, int count, bool includeHidden, CancellationToken cancellationToken)
    {
        var rows = db.Set<TRow>().AsQueryable();
        if (includeHidden) rows = rows.IncludeHidden();
        rows = rows.Where(specification).OrderBy(r => EF.Property<TId>(r, "Id"));
        var changed = _tracked.Where(t => db.Entry(t.Value.Row).State is EntityState.Added or EntityState.Modified).ToList();
        if (changed.Count == 0) return await rows.Take(count).ToListAsync(cancellationToken);

        List<TId> ids = [.. changed.Select(t => t.Key)];
        var stored = await rows.Where(r => !ids.Contains(EF.Property<TId>(r, "Id"))).Take(count).ToListAsync(cancellationToken);
        var visible = changed.Select(t => t.Value).Where(t => (includeHidden || !t.Current.IsHidden) && ScopeKeys.All(key => ValueOf(key, t.Row) is not { } value || key.Allows(db, value)));
        var matching = await ThatMatchAsync(specification, [.. visible.Select(t => t.Row)], cancellationToken);
        return [.. stored.Concat(matching).OrderBy(IdOf).Take(count)];
    }

    private async Task<List<TRow>> ThatMatchAsync(ISpecification<TRow> specification, List<TRow> rows, CancellationToken cancellationToken)
    {
        // Who and when are written at the commit, but may be asked for now.
        db.Audit();
        var where = specification.Where;
        foreach (var history in rows.SelectMany(row => db.Entry(row).Collections).Where(c => !c.IsLoaded && c.EntityEntry.State != EntityState.Added && Reads(where, c.Metadata.Name)))
            await history.LoadAsync(cancellationToken);
        try
        {
            return [.. rows.Where(RowCondition.Compile(where, db.Model))];
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"{NameOf(specification)} cannot be checked on a changed '{TAggregate.Name}' before the commit, as something in it works only in the database. Find by it first and change after.", exception);
        }
    }

    private static bool Reads(Expression where, string property)
    {
        var reads = new Reader(property);
        reads.Visit(where);
        return reads.Found;
    }

    /// <summary>Only its name: what is in it is the caller's.</summary>
    private static string NameOf(ISpecification<TRow> specification) => (specification is StateSpecification<TRow> state ? state.Inner : specification).GetType().Name;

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
    }

    private static object? ValueOf(IScopeKey key, TRow row) => typeof(TRow).GetProperty(key.Property)!.GetValue(row);

    private sealed record Tracked(TRow Row, TAggregate Current);

    private sealed class Reader(string property) : ExpressionVisitor
    {
        public bool Found { get; private set; }

        protected override Expression VisitMember(MemberExpression node)
        {
            Found |= node.Member.DeclaringType == typeof(TRow) && node.Member.Name == property;
            return base.VisitMember(node);
        }
    }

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
