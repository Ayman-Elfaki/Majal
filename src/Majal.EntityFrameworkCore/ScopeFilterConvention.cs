namespace Majal;

#nullable enable

/// <summary>
/// Adds the named <see cref="MajalQueryFilters.Scope"/> query filter to every entity whose
/// <see cref="ScopeKeyAttribute"/> key has type <typeparamref name="TKey"/> (or <c>TKey?</c>):
/// <c>!Scope.IsRestricted || Scope.Keys.Contains(e.Key)</c>. A row with a null key is visible only to an
/// unrestricted scope.
/// </summary>
public sealed class ScopeFilterConvention<TKey> : global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IModelFinalizingConvention
{
    private readonly global::Microsoft.EntityFrameworkCore.DbContext _context;

    /// <summary>Creates the convention for <paramref name="context"/>, which implements <see cref="IScopedDbContext{TKey}"/>.</summary>
    public ScopeFilterConvention(global::Microsoft.EntityFrameworkCore.DbContext context)
    {
        _context = context;
    }

    /// <inheritdoc />
    public void ProcessModelFinalizing(
        global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder modelBuilder,
        global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IConventionContext<global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder> context)
    {
        foreach (var entityType in modelBuilder.Metadata.GetEntityTypes())
        {
            if (entityType.BaseType is not null || entityType.IsOwned()) continue;

            var parameter = global::System.Linq.Expressions.Expression.Parameter(entityType.ClrType, "e");
            global::System.Linq.Expressions.Expression? filter = null;

            if (TryBuildClause(parameter, entityType.ClrType, entityType.ClrType) is { } rootClause)
            {
                filter = rootClause;
            }
            else
            {
                foreach (var derived in entityType.GetDerivedTypes())
                {
                    if (derived.BaseType is not null && MajalScopes.FindScopeKey(derived.BaseType.ClrType) is { Filtered: true }) continue;
                    if (TryBuildClause(global::System.Linq.Expressions.Expression.Convert(parameter, derived.ClrType), derived.ClrType, derived.ClrType) is not { } derivedClause)
                        continue;

                    var guarded = global::System.Linq.Expressions.Expression.OrElse(
                        global::System.Linq.Expressions.Expression.Not(global::System.Linq.Expressions.Expression.TypeIs(parameter, derived.ClrType)),
                        derivedClause);
                    filter = filter is null ? guarded : global::System.Linq.Expressions.Expression.AndAlso(filter, guarded);
                }
            }

            if (filter is not null)
                entityType.SetQueryFilter(MajalQueryFilters.Scope, global::System.Linq.Expressions.Expression.Lambda(filter, parameter));
        }
    }

    private global::System.Linq.Expressions.Expression? TryBuildClause(
        global::System.Linq.Expressions.Expression target, global::System.Type targetClrType, global::System.Type scopeOwnerType)
    {
        var key = MajalScopes.FindScopeKey(scopeOwnerType);
        if (key is null || !key.Filtered) return null;

        var keyType = key.Property.PropertyType;
        var isOptional = keyType != typeof(TKey) && global::System.Nullable.GetUnderlyingType(keyType) == typeof(TKey);
        if (keyType != typeof(TKey) && !isOptional) return null;

        // Read through the context so that EF Core evaluates the scope per query, not once at model building.
        var contextType = _context.GetType();
        var scopeProperty = contextType.GetProperty(nameof(IScopedDbContext<TKey>.Scope), typeof(IDataScope<TKey>))
            ?? typeof(IScopedDbContext<TKey>).GetProperty(nameof(IScopedDbContext<TKey>.Scope))!;
        var contextExpression = scopeProperty.DeclaringType == typeof(IScopedDbContext<TKey>)
            ? (global::System.Linq.Expressions.Expression)global::System.Linq.Expressions.Expression.Convert(
                global::System.Linq.Expressions.Expression.Constant(_context), typeof(IScopedDbContext<TKey>))
            : global::System.Linq.Expressions.Expression.Constant(_context);
        var scope = global::System.Linq.Expressions.Expression.Property(contextExpression, scopeProperty);

        var isRestricted = global::System.Linq.Expressions.Expression.Property(scope, nameof(IDataScope<TKey>.IsRestricted));
        var keys = global::System.Linq.Expressions.Expression.Property(scope, nameof(IDataScope<TKey>.Keys));

        global::System.Linq.Expressions.Expression keyExpr = global::System.Linq.Expressions.Expression.Property(target, key.Property);
        var contains = global::System.Linq.Enumerable.Single(
                typeof(global::System.Linq.Enumerable).GetMethods(),
                m => m.Name == nameof(global::System.Linq.Enumerable.Contains) && m.GetParameters().Length == 2)
            .MakeGenericMethod(typeof(TKey));

        global::System.Linq.Expressions.Expression visible;
        if (isOptional)
        {
            visible = global::System.Linq.Expressions.Expression.AndAlso(
                global::System.Linq.Expressions.Expression.NotEqual(keyExpr, global::System.Linq.Expressions.Expression.Constant(null, keyExpr.Type)),
                global::System.Linq.Expressions.Expression.Call(contains, keys,
                    global::System.Linq.Expressions.Expression.Property(keyExpr, "Value")));
        }
        else
        {
            visible = global::System.Linq.Expressions.Expression.Call(contains, keys, keyExpr);
        }

        return global::System.Linq.Expressions.Expression.OrElse(
            global::System.Linq.Expressions.Expression.Not(isRestricted), visible);
    }
}

/// <summary>Finds the scope keys of entities and the scopes of contexts.</summary>
public static class MajalScopes
{
    /// <summary>
    /// The <see cref="ScopeKeyAttribute"/> property of <paramref name="entityType"/> or one of its base types, or the
    /// <c>Id</c> of a <see cref="ScopeRootAttribute"/> entity.
    /// </summary>
    public static ScopeKey? FindScopeKey(global::System.Type entityType)
    {
        for (var type = entityType; type is not null; type = type.BaseType)
        {
            foreach (var property in type.GetProperties(
                         global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.Public |
                         global::System.Reflection.BindingFlags.NonPublic | global::System.Reflection.BindingFlags.DeclaredOnly))
            {
                var attribute = (ScopeKeyAttribute?)global::System.Attribute.GetCustomAttribute(property, typeof(ScopeKeyAttribute));
                if (attribute is not null) return new ScopeKey(property, attribute.Filtered);
            }

            var root = (ScopeRootAttribute?)global::System.Attribute.GetCustomAttribute(type, typeof(ScopeRootAttribute), inherit: false);
            if (root is not null && entityType.GetProperty("Id",
                    global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.Public |
                    global::System.Reflection.BindingFlags.NonPublic) is { } id)
                return new ScopeKey(id, root.Filtered);
        }

        return null;
    }

    private static readonly global::System.Collections.Concurrent.ConcurrentDictionary<global::System.Type, ScopeKey?> Keys = new();

    /// <summary>
    /// Throws a <see cref="ScopeViolationException"/> when an added, modified or deleted entity's filtered scope key
    /// (its current value, and for a modified or deleted row also its original one) is outside the context's
    /// restricted scope. The query filter hides such rows from reads; this keeps them from being written too.
    /// </summary>
    public static void EnsureWritable(
        global::Microsoft.EntityFrameworkCore.DbContext context,
        global::Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry)
    {
        if (entry.Metadata.IsOwned()) return;
        if (entry.State is not (global::Microsoft.EntityFrameworkCore.EntityState.Added
            or global::Microsoft.EntityFrameworkCore.EntityState.Modified
            or global::Microsoft.EntityFrameworkCore.EntityState.Deleted)) return;

        var key = Keys.GetOrAdd(entry.Metadata.ClrType, FindScopeKey);
        if (key is null || !key.Filtered) return;

        var keyType = global::System.Nullable.GetUnderlyingType(key.Property.PropertyType) ?? key.Property.PropertyType;
        var contract = typeof(IScopedDbContext<>).MakeGenericType(keyType);
        if (!contract.IsInstanceOfType(context)) return;

        var scope = contract.GetProperty(nameof(IScopedDbContext<object>.Scope))!.GetValue(context)!;
        var scopeType = typeof(IDataScope<>).MakeGenericType(keyType);
        if (!(bool)scopeType.GetProperty(nameof(IDataScope<object>.IsRestricted))!.GetValue(scope)!) return;
        var allowed = (global::System.Collections.IEnumerable)scopeType.GetProperty(nameof(IDataScope<object>.Keys))!.GetValue(scope)!;

        var property = entry.Property(key.Property.Name);
        Check(entry, key, allowed, property.CurrentValue);
        if (entry.State != global::Microsoft.EntityFrameworkCore.EntityState.Added)
            Check(entry, key, allowed, property.OriginalValue);
    }

    private static void Check(
        global::Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry,
        ScopeKey key,
        global::System.Collections.IEnumerable allowed,
        object? value)
    {
        if (value is not null)
            foreach (var allowedKey in allowed)
                if (Equals(allowedKey, value)) return;

        throw new ScopeViolationException(
            $"{entry.Metadata.ClrType.Name} with {key.Property.Name} '{value ?? "(none)"}' is outside the current data scope.");
    }

    /// <summary>One <see cref="ScopeFilterConvention{TKey}"/> for each <see cref="IScopedDbContext{TKey}"/> the context implements.</summary>
    public static global::System.Collections.Generic.IEnumerable<global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IConvention> ConventionsFor(
        global::Microsoft.EntityFrameworkCore.DbContext context)
    {
        foreach (var contract in context.GetType().GetInterfaces())
        {
            if (!contract.IsGenericType || contract.GetGenericTypeDefinition() != typeof(IScopedDbContext<>)) continue;

            var conventionType = typeof(ScopeFilterConvention<>).MakeGenericType(contract.GetGenericArguments());
            yield return (global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IConvention)
                global::System.Activator.CreateInstance(conventionType, context)!;
        }
    }
}

/// <summary>The property that scopes an entity, and whether it is filtered globally.</summary>
public sealed record ScopeKey(global::System.Reflection.PropertyInfo Property, bool Filtered);
