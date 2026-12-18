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
    /// The entity with <paramref name="id"/>, or a <see cref="NotFoundError"/> when there is none (or the query filters
    /// hide it): <see cref="GetAsync{TEntity, TId}"/> with the miss as a value instead of a <see cref="NotFoundException"/>.
    /// </summary>
    public static async global::System.Threading.Tasks.Task<Outcome<TEntity>> TryGetAsync<TEntity, TId>(
        this global::System.Linq.IQueryable<TEntity> source,
        TId id,
        global::System.Threading.CancellationToken cancellationToken = default)
        where TEntity : class, IEntity<TId>
    {
        if (source is null) throw new global::System.ArgumentNullException(nameof(source));

        var entity = global::System.Linq.Expressions.Expression.Parameter(typeof(TEntity), "e");
        var match = global::System.Linq.Expressions.Expression.Lambda<global::System.Func<TEntity, bool>>(
            IdEquals<TEntity, TId>(entity, id), entity);

        var found = await global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .FirstOrDefaultAsync(source, match, cancellationToken);
        if (found is null) return NotFoundError.For<TEntity>(id!);
        return new Outcome<TEntity>(found);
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

        return await global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
                   .FirstOrDefaultAsync(source, OwnedMatch<TEntity, TId, TKey>(owner, id), cancellationToken)
               ?? throw NotFoundException.For<TEntity>(id!);
    }

    /// <summary>
    /// The entity with <paramref name="id"/> when its <see cref="ScopeKeyAttribute"/> key is <paramref name="owner"/>;
    /// otherwise a <see cref="NotFoundError"/>, so that a caller cannot tell another owner's rows from missing ones.
    /// </summary>
    public static async global::System.Threading.Tasks.Task<Outcome<TEntity>> TryGetOwnedAsync<TEntity, TId, TKey>(
        this global::System.Linq.IQueryable<TEntity> source,
        TKey owner,
        TId id,
        global::System.Threading.CancellationToken cancellationToken = default)
        where TEntity : class, IEntity<TId>, IScoped<TKey>
    {
        if (source is null) throw new global::System.ArgumentNullException(nameof(source));

        var found = await global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .FirstOrDefaultAsync(source, OwnedMatch<TEntity, TId, TKey>(owner, id), cancellationToken);
        if (found is null) return NotFoundError.For<TEntity>(id!);
        return new Outcome<TEntity>(found);
    }

    /// <summary>Includes soft-deleted rows while keeping all other query filters active.</summary>
    public static global::System.Linq.IQueryable<TEntity> IncludeDeleted<TEntity>(
        this global::System.Linq.IQueryable<TEntity> source)
        where TEntity : class
    {
        if (source is null) throw new global::System.ArgumentNullException(nameof(source));

        return global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .IgnoreQueryFilters(source, MajalQueryFilters.SoftDeleteOnly);
    }

    /// <summary>Returns only soft-deleted rows while keeping all other query filters active.</summary>
    public static global::System.Linq.IQueryable<TEntity> OnlyDeleted<TEntity>(
        this global::System.Linq.IQueryable<TEntity> source)
        where TEntity : class, ISoftDeletable
    {
        if (source is null) throw new global::System.ArgumentNullException(nameof(source));

        return global::System.Linq.Queryable.Where(
            global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
                .IgnoreQueryFilters(source, MajalQueryFilters.SoftDeleteOnly),
            e => e.DeletedAt != null);
    }

    /// <summary>Lifts the scope query filter while keeping all other query filters active.</summary>
    public static global::System.Linq.IQueryable<TEntity> AllScopes<TEntity>(
        this global::System.Linq.IQueryable<TEntity> source)
        where TEntity : class
    {
        if (source is null) throw new global::System.ArgumentNullException(nameof(source));

        return global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .IgnoreQueryFilters(source, MajalQueryFilters.ScopeOnly);
    }

    /// <summary>Lifts the translation query filter while keeping all other query filters active.</summary>
    public static global::System.Linq.IQueryable<TEntity> AllLocales<TEntity>(
        this global::System.Linq.IQueryable<TEntity> source)
        where TEntity : class
    {
        if (source is null) throw new global::System.ArgumentNullException(nameof(source));

        return global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .IgnoreQueryFilters(source, MajalQueryFilters.TranslationOnly);
    }

    /// <summary>Lifts all Majal-managed query filters while keeping custom filters added under other names.</summary>
    public static global::System.Linq.IQueryable<TEntity> IgnoreMajalFilters<TEntity>(
        this global::System.Linq.IQueryable<TEntity> source)
        where TEntity : class
    {
        if (source is null) throw new global::System.ArgumentNullException(nameof(source));

        return global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .IgnoreQueryFilters(source, MajalQueryFilters.All);
    }

    private static global::System.Linq.Expressions.Expression<global::System.Func<TEntity, bool>> OwnedMatch<TEntity, TId, TKey>(
        TKey owner, TId id)
        where TEntity : class, IEntity<TId>, IScoped<TKey>
    {
        var scopeKey = MajalScopes.FindScopeKey(typeof(TEntity))
            ?? throw new global::System.InvalidOperationException($"{typeof(TEntity).Name} has no [ScopeKey] property.");

        var entity = global::System.Linq.Expressions.Expression.Parameter(typeof(TEntity), "e");
        var ownedBy = global::System.Linq.Expressions.Expression.Equal(
            global::System.Linq.Expressions.Expression.Property(entity, scopeKey.Property),
            Parameter(owner, scopeKey.Property.PropertyType));
        return global::System.Linq.Expressions.Expression.Lambda<global::System.Func<TEntity, bool>>(
            global::System.Linq.Expressions.Expression.AndAlso(IdEquals<TEntity, TId>(entity, id), ownedBy), entity);
    }

    /// <summary>
    /// Throws a <see cref="DomainException"/> with <paramref name="message"/> when an entity other than
    /// <paramref name="except"/> matches <paramref name="clash"/>, such as a name or slug that must be unique. Pass the
    /// entity being edited as <paramref name="except"/>, or <see langword="null"/> when creating one.
    /// </summary>
    /// <remarks>
    /// By default the check ignores the query filters, so that soft-deleted rows and rows outside the current scope
    /// clash too, exactly as a plain unique index sees them. Pass <paramref name="ignoreQueryFilters"/> as
    /// <see langword="false"/> when the index is filtered the same way (a unique index of a soft-deletable entity is,
    /// through <see cref="SoftDeleteUniqueIndexConvention"/>), or put the scope into <paramref name="clash"/>. Keep the unique index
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

    /// <summary>
    /// Lifts the scope filter and shows the rows of <paramref name="scope"/> together with the global rows (a
    /// <see langword="null"/> <see cref="ScopeKeyAttribute"/> key), such as hotel-wide announcements next to a
    /// branch's own. The other query filters still apply, and writes are still checked against the context's scope,
    /// so a restricted caller can read a global row but not change it.
    /// </summary>
    /// <exception cref="global::System.InvalidOperationException">
    /// <typeparamref name="TEntity"/> has no <see cref="ScopeKeyAttribute"/> key of type <typeparamref name="TKey"/>.
    /// </exception>
    public static global::System.Linq.IQueryable<TEntity> VisibleOrGlobal<TEntity, TKey>(
        this global::System.Linq.IQueryable<TEntity> source,
        IDataScope<TKey> scope)
        where TEntity : class
    {
        if (source is null) throw new global::System.ArgumentNullException(nameof(source));
        if (scope is null) throw new global::System.ArgumentNullException(nameof(scope));

        var scopeKey = MajalScopes.FindScopeKey(typeof(TEntity))
            ?? throw new global::System.InvalidOperationException($"{typeof(TEntity).Name} has no [ScopeKey] property.");
        var keyType = scopeKey.Property.PropertyType;
        var underlying = global::System.Nullable.GetUnderlyingType(keyType);
        if ((underlying ?? keyType) != typeof(TKey))
            throw new global::System.InvalidOperationException(
                $"The [ScopeKey] of {typeof(TEntity).Name} is a {keyType.Name}, not a {typeof(TKey).Name}.");

        var unfiltered = global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .IgnoreQueryFilters(source, MajalQueryFilters.ScopeOnly);
        if (!scope.IsRestricted) return unfiltered;

        var entity = global::System.Linq.Expressions.Expression.Parameter(typeof(TEntity), "e");
        var key = global::System.Linq.Expressions.Expression.Property(entity, scopeKey.Property);
        var keys = Parameter<global::System.Collections.Generic.IEnumerable<TKey>>(
            global::System.Linq.Enumerable.ToList(scope.Keys), typeof(global::System.Collections.Generic.IEnumerable<TKey>));
        var contains = global::System.Linq.Expressions.Expression.Call(
            typeof(global::System.Linq.Enumerable), nameof(global::System.Linq.Enumerable.Contains), [typeof(TKey)],
            keys, underlying is null ? key : global::System.Linq.Expressions.Expression.Property(key, "Value"));

        global::System.Linq.Expressions.Expression visible = contains;
        if (underlying is not null || !keyType.IsValueType)
            visible = global::System.Linq.Expressions.Expression.OrElse(
                global::System.Linq.Expressions.Expression.Equal(key, global::System.Linq.Expressions.Expression.Constant(null, keyType)),
                contains);

        return global::System.Linq.Queryable.Where(unfiltered,
            global::System.Linq.Expressions.Expression.Lambda<global::System.Func<TEntity, bool>>(visible, entity));
    }

    /// <summary>
    /// Whether every id in <paramref name="ids"/> names a row of <paramref name="source"/> that the caller can see (the
    /// query filters apply: soft-deleted rows and rows outside the scope count as missing). Duplicates count once, and an
    /// empty list passes. Use it before storing references, such as the branches a coupon applies to.
    /// </summary>
    public static async global::System.Threading.Tasks.Task<bool> AllVisibleAsync<TEntity, TId>(
        this global::System.Linq.IQueryable<TEntity> source,
        global::System.Collections.Generic.IEnumerable<TId> ids,
        global::System.Threading.CancellationToken cancellationToken = default)
        where TEntity : class, IEntity<TId>
    {
        if (source is null) throw new global::System.ArgumentNullException(nameof(source));
        if (ids is null) throw new global::System.ArgumentNullException(nameof(ids));

        var distinct = global::System.Linq.Enumerable.ToList(global::System.Linq.Enumerable.Distinct(ids));
        if (distinct.Count == 0) return true;

        var entity = global::System.Linq.Expressions.Expression.Parameter(typeof(TEntity), "e");
        var contains = global::System.Linq.Expressions.Expression.Call(
            typeof(global::System.Linq.Enumerable), nameof(global::System.Linq.Enumerable.Contains), [typeof(TId)],
            Parameter<global::System.Collections.Generic.IEnumerable<TId>>(distinct, typeof(global::System.Collections.Generic.IEnumerable<TId>)),
            global::System.Linq.Expressions.Expression.Property(entity, nameof(IEntity<TId>.Id)));
        var found = await global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.CountAsync(
            source, global::System.Linq.Expressions.Expression.Lambda<global::System.Func<TEntity, bool>>(contains, entity),
            cancellationToken).ConfigureAwait(false);
        return found == distinct.Count;
    }

    /// <summary>
    /// One value per id, such as the names to show next to the ids a list holds: <c>await db.Branches.LookupAsync(ids,
    /// b =&gt; b.Name, cancellationToken: ct)</c>. Runs one query for the distinct ids and skips the query when there are none. Soft-deleted
    /// rows are included by default, because a record that still points at a deleted row should still show its name; the
    /// other query filters (scope, translation) apply. Ids with no visible row are left out of the result.
    /// </summary>
    public static async global::System.Threading.Tasks.Task<global::System.Collections.Generic.Dictionary<TId, TValue>> LookupAsync<TEntity, TId, TValue>(
        this global::System.Linq.IQueryable<TEntity> source,
        global::System.Collections.Generic.IEnumerable<TId> ids,
        global::System.Linq.Expressions.Expression<global::System.Func<TEntity, TValue>> selector,
        bool includeDeleted = true,
        global::System.Threading.CancellationToken cancellationToken = default)
        where TEntity : class, IEntity<TId>
        where TId : notnull
    {
        if (source is null) throw new global::System.ArgumentNullException(nameof(source));
        if (ids is null) throw new global::System.ArgumentNullException(nameof(ids));
        if (selector is null) throw new global::System.ArgumentNullException(nameof(selector));

        var distinct = global::System.Linq.Enumerable.ToList(global::System.Linq.Enumerable.Distinct(ids));
        if (distinct.Count == 0) return new global::System.Collections.Generic.Dictionary<TId, TValue>();

        if (includeDeleted && typeof(ISoftDeletable).IsAssignableFrom(typeof(TEntity)))
            source = global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
                .IgnoreQueryFilters(source, MajalQueryFilters.SoftDeleteOnly);

        var entity = selector.Parameters[0];
        var id = global::System.Linq.Expressions.Expression.Property(entity, nameof(IEntity<TId>.Id));
        var contains = global::System.Linq.Expressions.Expression.Call(
            typeof(global::System.Linq.Enumerable), nameof(global::System.Linq.Enumerable.Contains), [typeof(TId)],
            Parameter<global::System.Collections.Generic.IEnumerable<TId>>(distinct, typeof(global::System.Collections.Generic.IEnumerable<TId>)),
            id);
        var pair = global::System.Linq.Expressions.Expression.New(
            typeof(global::System.Collections.Generic.KeyValuePair<TId, TValue>).GetConstructor([typeof(TId), typeof(TValue)])!,
            id, selector.Body);

        var rows = await global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
            global::System.Linq.Queryable.Select(
                global::System.Linq.Queryable.Where(source,
                    global::System.Linq.Expressions.Expression.Lambda<global::System.Func<TEntity, bool>>(contains, entity)),
                global::System.Linq.Expressions.Expression.Lambda<global::System.Func<TEntity, global::System.Collections.Generic.KeyValuePair<TId, TValue>>>(pair, entity)),
            cancellationToken).ConfigureAwait(false);

        var result = new global::System.Collections.Generic.Dictionary<TId, TValue>(rows.Count);
        foreach (var row in rows) result[row.Key] = row.Value;
        return result;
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

/// <summary>Optimistic concurrency checks for aggregates.</summary>
public static class MajalConcurrencyExtensions
{
    /// <summary>
    /// Makes the next save of <paramref name="aggregate"/> fail unless it is still at <paramref name="expectedVersion"/>,
    /// the version the caller read (an edit form loaded a while ago, for example). Without this, a save compares
    /// against the version just loaded, so a stale edit silently overwrites newer changes. Does nothing when
    /// <paramref name="expectedVersion"/> is <see langword="null"/>.
    /// </summary>
    /// <exception cref="global::Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException">
    /// The aggregate has moved on from <paramref name="expectedVersion"/>; map it to HTTP 409.
    /// </exception>
    public static void AssertVersion<TAggregate>(
        this global::Microsoft.EntityFrameworkCore.DbContext context,
        TAggregate aggregate,
        uint? expectedVersion)
        where TAggregate : class, IAggregate
    {
        if (context is null) throw new global::System.ArgumentNullException(nameof(context));
        if (aggregate is null) throw new global::System.ArgumentNullException(nameof(aggregate));
        if (expectedVersion is not { } expected) return;

        if (aggregate.Version != expected)
            throw new global::Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException(
                $"{typeof(TAggregate).Name} is at version {aggregate.Version}, not {expected}: it changed since it was read.");

        // Pin the original value, so that the UPDATE checks the caller's version even if the row is refreshed.
        context.Entry(aggregate).Property(nameof(IAggregate.Version)).OriginalValue = expected;
    }
}
