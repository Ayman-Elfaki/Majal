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
            // Check if the entity implements ISoftDeletable
            if (!typeof(global::Majal.ISoftDeletable).IsAssignableFrom(entityType.ClrType)) continue;

            // If it's a derived type and its base type also implements ISoftDeletable, skip it
            // because the filter should be applied to the root of the hierarchy.
            if (entityType.BaseType != null && typeof(global::Majal.ISoftDeletable).IsAssignableFrom(entityType.BaseType.ClrType)) continue;

            // t => t.DeletedAt == null
            var parameter = global::System.Linq.Expressions.Expression.Parameter(entityType.ClrType, "t");
            var deletedAt = global::System.Linq.Expressions.Expression.Property(parameter, nameof(global::Majal.ISoftDeletable.DeletedAt));
            var body = global::System.Linq.Expressions.Expression.Equal(deletedAt, global::System.Linq.Expressions.Expression.Constant(null, typeof(global::System.DateTimeOffset?)));
            var lambda = global::System.Linq.Expressions.Expression.Lambda(body, parameter);

            entityType.SetQueryFilter(MajalQueryFilters.SoftDelete, lambda);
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
