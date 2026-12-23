using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace Majal;

/// <summary>Names of the query filters, for <c>IgnoreQueryFilters</c>.</summary>
public static class MajalFilters
{
    /// <summary>Leaves out aggregates in a hidden state. Prefer <c>IncludeHidden()</c>.</summary>
    public const string Hidden = "majal:hidden";

    /// <summary>
    /// Limits rows to what the caller may see. Ignoring it shows everybody's data; run the work with <c>ActAsSystem()</c> or
    /// widen the caller's scope instead.
    /// </summary>
    public const string Scope = "majal:scope";
}

internal sealed class HiddenRows : IHiddenRows
{
    public IQueryable<TRow> Include<TRow>(IQueryable<TRow> rows)
        where TRow : class =>
        rows.IgnoreQueryFilters([MajalFilters.Hidden]);
}

/// <summary>A property that says whom a row belongs to.</summary>
internal interface IScopeKey
{
    string Property { get; }

    /// <summary>Whether the caller may save a row with this value.</summary>
    bool Allows(MajalDbContext db, object? value);
}

internal sealed record ScopeKey<TKey>(string Property) : IScopeKey
    where TKey : notnull
{
    public bool Allows(MajalDbContext db, object? value) =>
        db.SeesAll<TKey>() || (value is TKey key && db.ScopeKeys<TKey>().Contains(key));

    /// <summary>
    /// The filter reads the scope from the context it runs in: the model with the filter is shared by all contexts, so a
    /// value put in here would be the first caller's for everybody.
    /// </summary>
    public static Expression<Func<TRow, bool>> Filter<TRow>(MajalDbContext db, string property)
    {
        var row = Expression.Parameter(typeof(TRow), "row");
        var context = Expression.Constant(db, db.GetType());
        var key = Expression.Property(row, property);
        Expression value = Nullable.GetUnderlyingType(key.Type) is null ? key : Expression.Property(key, "Value");
        Expression own = Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [typeof(TKey)],
            Expression.Call(context, nameof(MajalDbContext.ScopeKeys), [typeof(TKey)]), value);
        // What belongs to nobody in particular is for everyone to see.
        if (!key.Type.IsValueType || Nullable.GetUnderlyingType(key.Type) is not null)
            own = Expression.OrElse(Expression.Equal(key, Expression.Constant(null, key.Type)), own);
        return Expression.Lambda<Func<TRow, bool>>(Expression.OrElse(Expression.Call(context, nameof(MajalDbContext.SeesAll), [typeof(TKey)]), own), row);
    }
}
