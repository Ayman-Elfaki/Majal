namespace Majal;

#nullable enable

/// <summary>An EF Core model-finalizing convention that applies the named soft-delete query filter to hide deleted entities.</summary>
public class SoftDeleteFilterConvention()
    : global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IModelFinalizingConvention
{
    /// <inheritdoc />
    public void ProcessModelFinalizing(
        global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder modelBuilder,
        global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IConventionContext<global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder> context)
    {
        foreach (var entityType in modelBuilder.Metadata.GetEntityTypes())
        {
            // EF Core only allows query filters on root non-owned entity types.
            if (entityType.BaseType is not null || entityType.IsOwned()) continue;

            var parameter = global::System.Linq.Expressions.Expression.Parameter(entityType.ClrType, "t");
            global::System.Linq.Expressions.Expression? filter = null;

            if (typeof(global::Majal.ISoftDeletable).IsAssignableFrom(entityType.ClrType))
            {
                var deletedAt = global::System.Linq.Expressions.Expression.Property(parameter, nameof(global::Majal.ISoftDeletable.DeletedAt));
                filter = global::System.Linq.Expressions.Expression.Equal(deletedAt, global::System.Linq.Expressions.Expression.Constant(null, typeof(global::System.DateTimeOffset?)));
            }
            else
            {
                foreach (var derived in entityType.GetDerivedTypes())
                {
                    if (!typeof(global::Majal.ISoftDeletable).IsAssignableFrom(derived.ClrType)) continue;
                    if (derived.BaseType is not null && typeof(global::Majal.ISoftDeletable).IsAssignableFrom(derived.BaseType.ClrType)) continue;

                    var cast = global::System.Linq.Expressions.Expression.Convert(parameter, derived.ClrType);
                    var deletedAt = global::System.Linq.Expressions.Expression.Property(cast, nameof(global::Majal.ISoftDeletable.DeletedAt));
                    var clause = global::System.Linq.Expressions.Expression.OrElse(
                        global::System.Linq.Expressions.Expression.Not(global::System.Linq.Expressions.Expression.TypeIs(parameter, derived.ClrType)),
                        global::System.Linq.Expressions.Expression.Equal(deletedAt, global::System.Linq.Expressions.Expression.Constant(null, typeof(global::System.DateTimeOffset?))));
                    filter = filter is null ? clause : global::System.Linq.Expressions.Expression.AndAlso(filter, clause);
                }
            }

            if (filter is not null)
                entityType.SetQueryFilter(MajalQueryFilters.SoftDelete, global::System.Linq.Expressions.Expression.Lambda(filter, parameter));
        }
    }
}

/// <summary>The names of Majal's global query filters, for <c>IgnoreQueryFilters</c>.</summary>
public static class MajalQueryFilters
{
    /// <summary>Hides soft-deleted rows.</summary>
    public const string SoftDelete = "soft-delete";

    /// <summary>Keeps the rows in the context's current locale.</summary>
    public const string Translation = "translation";

    /// <summary>Limits <c>[ScopeKey]</c> entities to the context's current scope.</summary>
    public const string Scope = "scope";

    /// <summary>For <c>IgnoreQueryFilters</c>: shows every scope, keeping every other filter.</summary>
    public static readonly string[] ScopeOnly = [Scope];

    /// <summary>For <c>IgnoreQueryFilters</c>: shows soft-deleted rows, keeping every other filter.</summary>
    public static readonly string[] SoftDeleteOnly = [SoftDelete];

    /// <summary>For <c>IgnoreQueryFilters</c>: shows every locale, keeping every other filter.</summary>
    public static readonly string[] TranslationOnly = [Translation];

    /// <summary>
    /// For <c>IgnoreQueryFilters</c>: lifts every Majal filter. Unlike <c>IgnoreQueryFilters()</c> without names, it
    /// keeps filters added later under other names.
    /// </summary>
    public static readonly string[] All = [SoftDelete, Translation, Scope];
}

/// <summary>Provides EF Core extension methods for working with the soft-delete query filter.</summary>
public static class SoftDeletableEfCoreExtensions
{
    /// <summary>Returns a queryable that includes soft-deleted rows, keeping every other query filter.</summary>
    public static global::System.Linq.IQueryable<TEntity> IgnoreSoftDeleteFilter<TEntity>(
        this global::System.Linq.IQueryable<TEntity> source)
                 where TEntity : class
    {
        return global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .IgnoreQueryFilters(source, MajalQueryFilters.SoftDeleteOnly);
    }
}
