namespace Majal;

#nullable enable

/// <summary>Free-text search over <see cref="SearchableAttribute"/> properties, and conditional filters.</summary>
public static class MajalSearch
{
    private static readonly global::System.Collections.Concurrent.ConcurrentDictionary<global::System.Type, global::System.Reflection.PropertyInfo[]> Searchable = new();

    private static readonly global::System.Reflection.MethodInfo Like = typeof(global::Microsoft.EntityFrameworkCore.DbFunctionsExtensions)
        .GetMethod(nameof(global::Microsoft.EntityFrameworkCore.DbFunctionsExtensions.Like),
            [typeof(global::Microsoft.EntityFrameworkCore.DbFunctions), typeof(string), typeof(string), typeof(string)])!;

    /// <summary>
    /// Keeps the rows where any <see cref="SearchableAttribute"/> property of <typeparamref name="TEntity"/> contains
    /// <paramref name="term"/> (trimmed, with <c>%</c>, <c>_</c> and the escape character matched literally). A
    /// <see langword="null"/> or blank term leaves the query as it is; a <see langword="null"/> column never matches.
    /// </summary>
    /// <remarks>
    /// Whether the match ignores case is up to the database: SQLite and SQL Server's default collations do, PostgreSQL
    /// does not (use a case-insensitive collation or <c>citext</c> for the searchable columns there).
    /// </remarks>
    /// <exception cref="global::System.InvalidOperationException">
    /// <typeparamref name="TEntity"/> has no <see cref="SearchableAttribute"/> property, or one that is not a string.
    /// </exception>
    public static global::System.Linq.IQueryable<TEntity> Search<TEntity>(
        this global::System.Linq.IQueryable<TEntity> source,
        string? term)
    {
        if (source is null) throw new global::System.ArgumentNullException(nameof(source));
        if (string.IsNullOrWhiteSpace(term)) return source;

        var properties = PropertiesOf(typeof(TEntity));
        var pattern = LikePattern.Contains(term!);
        global::System.Linq.Expressions.Expression<global::System.Func<string>> capture = () => pattern;

        var entity = global::System.Linq.Expressions.Expression.Parameter(typeof(TEntity), "e");
        global::System.Linq.Expressions.Expression? any = null;
        foreach (var property in properties)
        {
            global::System.Linq.Expressions.Expression raw = global::System.Linq.Expressions.Expression.Property(entity, property);
            var value = property.PropertyType == typeof(string)
                ? raw
                : global::System.Linq.Expressions.Expression.Convert(raw, typeof(string));
            global::System.Linq.Expressions.Expression match = global::System.Linq.Expressions.Expression.Call(Like,
                global::System.Linq.Expressions.Expression.Constant(global::Microsoft.EntityFrameworkCore.EF.Functions),
                value, capture.Body, global::System.Linq.Expressions.Expression.Constant(LikePattern.Escape));
            if (!property.PropertyType.IsValueType || global::System.Nullable.GetUnderlyingType(property.PropertyType) is not null)
            {
                match = global::System.Linq.Expressions.Expression.AndAlso(
                    global::System.Linq.Expressions.Expression.NotEqual(raw, global::System.Linq.Expressions.Expression.Constant(null, property.PropertyType)),
                    match);
            }
            any = any is null ? match : global::System.Linq.Expressions.Expression.OrElse(any, match);
        }

        return global::System.Linq.Queryable.Where(source,
            global::System.Linq.Expressions.Expression.Lambda<global::System.Func<TEntity, bool>>(any!, entity));
    }

    /// <summary>Applies <paramref name="predicate"/> only when <paramref name="condition"/> holds, such as when a filter was given.</summary>
    public static global::System.Linq.IQueryable<TEntity> WhereIf<TEntity>(
        this global::System.Linq.IQueryable<TEntity> source,
        bool condition,
        global::System.Linq.Expressions.Expression<global::System.Func<TEntity, bool>> predicate)
    {
        if (source is null) throw new global::System.ArgumentNullException(nameof(source));
        if (predicate is null) throw new global::System.ArgumentNullException(nameof(predicate));
        return condition ? global::System.Linq.Queryable.Where(source, predicate) : source;
    }

    /// <summary>The <see cref="SearchableAttribute"/> properties of <paramref name="type"/>.</summary>
    public static global::System.Collections.Generic.IReadOnlyList<global::System.Reflection.PropertyInfo> PropertiesOf(global::System.Type type) =>
        Searchable.GetOrAdd(type, static t =>
        {
            var found = new global::System.Collections.Generic.List<global::System.Reflection.PropertyInfo>();
            foreach (var property in t.GetProperties(global::System.Reflection.BindingFlags.Public | global::System.Reflection.BindingFlags.NonPublic | global::System.Reflection.BindingFlags.Instance))
            {
                if (!global::System.Attribute.IsDefined(property, typeof(SearchableAttribute), inherit: true)) continue;
                if (property.PropertyType != typeof(string) && !typeof(IValueObject<string>).IsAssignableFrom(property.PropertyType))
                    throw new global::System.InvalidOperationException(
                        $"{t.Name}.{property.Name} is [Searchable] but is a {property.PropertyType.Name}; only string or string value-object properties can be searched.");
                found.Add(property);
            }

            if (found.Count == 0)
                throw new global::System.InvalidOperationException($"{t.Name} has no [Searchable] property.");
            return found.ToArray();
        });
}
