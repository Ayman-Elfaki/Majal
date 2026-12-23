using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Update;

namespace Majal;

/// <summary>
/// Tells whether a save failed because another row has what only one may have, and what that is called. Every database has its
/// own error for that, so this looks for the other row instead. As long as there is one, the save cannot succeed.
/// </summary>
internal sealed class UniqueRules : IModuleVisitor, IRowShape
{
    private static readonly ConcurrentDictionary<Type, UniqueRules> Cache = new();

    private static readonly MethodInfo Search = typeof(UniqueRules).GetMethod(nameof(IsStoredAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    private readonly Dictionary<Type, (string Name, List<Rule> Rules)> _rows = [];
    private List<Rule> _rules = [];

    /// <param name="States">Where it holds; everywhere when there are none.</param>
    private sealed record Rule(IReadOnlyList<string> Properties, IReadOnlyList<string> States);

    void IModuleVisitor.Aggregate<TAggregate, TId, TRow>()
    {
        _rows[typeof(TRow)] = (TAggregate.Name, _rules = []);
        TAggregate.Describe(this);
    }

    void IRowShape.Entities<TEntity, TId, TRow>(string property, bool isLoaded) => _rows[typeof(TRow)] = (MajalDbContext.Snake(typeof(TEntity).Name), []);

    void IRowShape.Unique(string[] properties, string[] states) => _rules.Add(new Rule(properties, states));

    private static UniqueRules Of(Type context) => Cache.GetOrAdd(context, static type =>
    {
        var read = new UniqueRules();
        ModuleSet.Of(type).Accept(read);
        return read;
    });

    /// <summary>Whether a saved row leaves the states of a rule, so that another may take its place, and whether it enters some.</summary>
    public static (bool Leaves, bool Enters) MoveOf(IUpdateEntry row)
    {
        if (row.Context is not MajalDbContext db || !Of(db.GetType())._rows.TryGetValue(row.EntityType.ClrType, out var known) || known.Rules.Count == 0) return default;
        var state = row.EntityType.FindProperty(nameof(IRow.State))!;
        var (before, after) = (row.EntityState == EntityState.Added ? "" : (string)row.GetOriginalValue(state)!, (string)row.GetCurrentValue(state)!);
        if (before == after) return default;
        var some = known.Rules.Where(r => r.States.Count > 0).ToList();
        return (some.Any(r => r.States.Contains(before) && !r.States.Contains(after)), some.Any(r => !r.States.Contains(before) && r.States.Contains(after)));
    }

    /// <summary>The name of what there would be twice, or <see langword="null"/>.</summary>
    public static async Task<string?> FindTakenAsync(MajalDbContext db, CancellationToken cancellationToken)
    {
        var rules = Of(db.GetType());
        var changed = db.ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified && rules._rows.ContainsKey(e.Metadata.ClrType)).ToList();
        foreach (var row in changed)
        {
            var (name, own) = rules._rows[row.Metadata.ClrType];
            // An index of the application counts too, unless it has a filter, which is SQL and only the database can read it.
            var others = row.Metadata.GetIndexes().Where(i => i.IsUnique && i.GetFilter() is null && i.Properties.All(p => p.DeclaringType == row.Metadata))
                .Select(i => new Rule([.. i.Properties.Select(p => p.Name)], []));
            foreach (var rule in own.Concat(others))
            {
                // Without a value there is nothing that another could have too.
                if (!IsUnder(rule, row) || rule.Properties.Any(p => row.Property(p).CurrentValue is null)) continue;
                if (changed.Any(other => other.Entity != row.Entity && other.Metadata == row.Metadata && IsUnder(rule, other) && rule.Properties.All(p => Equals(other.Property(p).CurrentValue, row.Property(p).CurrentValue))))
                    return name;
                if (await (Task<bool>)Search.MakeGenericMethod(row.Metadata.ClrType).Invoke(null, [db, rule, row, changed, cancellationToken])!) return name;
            }
        }

        return null;
    }

    private static bool IsUnder(Rule rule, EntityEntry row) => rule.States.Count == 0 || rule.States.Contains((string)row.Property(nameof(IRow.State)).CurrentValue!);

    /// <summary>Whether a row that stays as it is has the same. Whose it is does not matter, nor whether it is hidden: the index counts it.</summary>
    private static async Task<bool> IsStoredAsync<TRow>(MajalDbContext db, Rule rule, EntityEntry row, List<EntityEntry> changed, CancellationToken cancellationToken)
        where TRow : class
    {
        var parameter = Expression.Parameter(typeof(TRow), "row");
        var conditions = rule.Properties.Select(name => row.Property(name)).Select(property =>
        {
            var type = property.Metadata.ClrType;
            return (Expression)Expression.Equal(Property(type, property.Metadata.Name), Expression.Constant(property.CurrentValue, type));
        }).ToList();
        if (rule.States.Count > 0) conditions.Add(rule.States.Select(state => Expression.Equal(Property(typeof(string), nameof(IRow.State)), Expression.Constant(state))).Aggregate(Expression.OrElse));

        var same = await db.Set<TRow>().IgnoreQueryFilters().IgnoreAutoIncludes().AsNoTracking()
            .Where(Expression.Lambda<Func<TRow, bool>>(conditions.Aggregate(Expression.AndAlso), parameter)).Take(changed.Count + 1).ToListAsync(cancellationToken);
        return same.Any(stored => !changed.Any(entry => entry.Metadata == row.Metadata && KeyOf(entry).SequenceEqual(KeyOf(db.Entry(stored)))));

        Expression Property(Type type, string name) => Expression.Call(typeof(EF), nameof(EF.Property), [type], parameter, Expression.Constant(name));

        static IEnumerable<object?> KeyOf(EntityEntry entry) => entry.Metadata.FindPrimaryKey()!.Properties.Select(p => entry.Property(p).CurrentValue);
    }
}
