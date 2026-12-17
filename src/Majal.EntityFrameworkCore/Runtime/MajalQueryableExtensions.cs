namespace Majal;

#nullable enable

/// <summary>Query helpers for Majal entities.</summary>
public static class MajalQueryableExtensions
{
    /// <summary>The entity with <paramref name="id"/>, or a <see cref="NotFoundException"/> when there is none (or the query filters hide it).</summary>
    public static async global::System.Threading.Tasks.Task<TEntity> GetAsync<TEntity, TId>(
        this global::System.Linq.IQueryable<TEntity> source,
        TId id,
        global::System.Threading.CancellationToken cancellationToken = default)
        where TEntity : class, IEntity<TId>
    {
        if (source is null) throw new global::System.ArgumentNullException(nameof(source));

        var entity = global::System.Linq.Expressions.Expression.Parameter(typeof(TEntity), "e");
        var match = global::System.Linq.Expressions.Expression.Lambda<global::System.Func<TEntity, bool>>(
            IdEquals<TEntity, TId>(entity, id), entity);

        return await global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
                   .FirstOrDefaultAsync(source, match, cancellationToken)
               ?? throw NotFoundException.For<TEntity>(id!);
    }

    /// <summary>
    /// The entity with <paramref name="id"/> when its <see cref="ScopeKeyAttribute"/> key is <paramref name="owner"/>;
    /// otherwise a <see cref="NotFoundException"/>, so that a caller cannot tell another owner's rows from missing ones.
    /// </summary>
    public static async global::System.Threading.Tasks.Task<TEntity> GetOwnedAsync<TEntity, TId, TKey>(
        this global::System.Linq.IQueryable<TEntity> source,
        TKey owner,
        TId id,
        global::System.Threading.CancellationToken cancellationToken = default)
        where TEntity : class, IEntity<TId>, IScoped<TKey>
    {
        if (source is null) throw new global::System.ArgumentNullException(nameof(source));

        var scopeKey = MajalScopes.FindScopeKey(typeof(TEntity))
            ?? throw new global::System.InvalidOperationException($"{typeof(TEntity).Name} has no [ScopeKey] property.");

        var entity = global::System.Linq.Expressions.Expression.Parameter(typeof(TEntity), "e");
        var ownedBy = global::System.Linq.Expressions.Expression.Equal(
            global::System.Linq.Expressions.Expression.Property(entity, scopeKey.Property),
            Parameter(owner, scopeKey.Property.PropertyType));
        var match = global::System.Linq.Expressions.Expression.Lambda<global::System.Func<TEntity, bool>>(
            global::System.Linq.Expressions.Expression.AndAlso(IdEquals<TEntity, TId>(entity, id), ownedBy), entity);

        return await global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
                   .FirstOrDefaultAsync(source, match, cancellationToken)
               ?? throw NotFoundException.For<TEntity>(id!);
    }

    /// <summary>
    /// Throws a <see cref="DomainException"/> with <paramref name="message"/> when an entity other than
    /// <paramref name="except"/> matches <paramref name="clash"/>, such as a name or slug that must be unique. Pass the
    /// entity being edited as <paramref name="except"/>, or <see langword="null"/> when creating one.
    /// </summary>
    /// <remarks>
    /// By default the check ignores the query filters, so that soft-deleted rows and rows outside the current scope
    /// clash too, exactly as a plain unique index sees them. Pass <paramref name="ignoreQueryFilters"/> as
    /// <see langword="false"/> when the index is filtered the same way (for example
    /// <c>HasFilter(""DeletedAt" IS NULL")</c>), or put the scope into <paramref name="clash"/>. Keep the unique index
    /// either way: two concurrent requests can both pass the check.
    /// </remarks>
    public static async global::System.Threading.Tasks.Task EnsureUniqueAsync<TEntity>(
        this global::System.Linq.IQueryable<TEntity> source,
        global::System.Linq.Expressions.Expression<global::System.Func<TEntity, bool>> clash,
        TEntity? except,
        string message,
        string? code = "not_unique",
        bool ignoreQueryFilters = true,
        global::System.Threading.CancellationToken cancellationToken = default)
        where TEntity : class
    {
        if (source is null) throw new global::System.ArgumentNullException(nameof(source));

        if (ignoreQueryFilters)
            source = global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.IgnoreQueryFilters(source);
        var candidates = global::System.Linq.Queryable.Where(source, clash);
        if (except is not null)
            candidates = global::System.Linq.Queryable.Where(candidates, e => e != except);

        var taken = await global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .AnyAsync(candidates, cancellationToken);
        Guard.Against(taken, message, code);
    }

    private static global::System.Linq.Expressions.Expression IdEquals<TEntity, TId>(
        global::System.Linq.Expressions.ParameterExpression entity, TId id) =>
        global::System.Linq.Expressions.Expression.Equal(
            global::System.Linq.Expressions.Expression.Property(entity, nameof(IEntity<TId>.Id)),
            Parameter(id, typeof(TId)));

    /// <summary>A captured value, so that EF Core sends it as a SQL parameter rather than inlining it.</summary>
    private static global::System.Linq.Expressions.Expression Parameter<T>(T value, global::System.Type type)
    {
        global::System.Linq.Expressions.Expression<global::System.Func<T>> capture = () => value;
        return capture.Body.Type == type
            ? capture.Body
            : global::System.Linq.Expressions.Expression.Convert(capture.Body, type);
    }
}
