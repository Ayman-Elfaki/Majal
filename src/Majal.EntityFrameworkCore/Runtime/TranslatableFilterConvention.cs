namespace Majal;

#nullable enable

/// <summary>An EF Core model-finalizing convention that applies a locale-based global query filter to translatable entities.</summary>
public class TranslatableFilterConvention<TLocale,TContext>(TContext dbContext)
    : global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IModelFinalizingConvention
    where TContext : global::Microsoft.EntityFrameworkCore.DbContext, global::Majal.ITranslatableDbContext<TLocale>
{
    /// <inheritdoc />
    public void ProcessModelFinalizing(
        global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder modelBuilder,
        global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IConventionContext<global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder> context)
    {
        foreach (var entityType in modelBuilder.Metadata.GetEntityTypes())
        {
            // Check if the entity implements ITranslatable
            if (!typeof(global::Majal.ITranslatable<TLocale>).IsAssignableFrom(entityType.ClrType)) continue;

            // If it's a derived type and its base type also implements ITranslatable, skip it
            // because the filter should be applied to the root of the hierarchy.
            if (entityType.BaseType != null && 
                    typeof(global::Majal.ITranslatable<TLocale>)
                         .IsAssignableFrom(entityType.BaseType.ClrType)) continue;

            // Equivalent to: t => t.Locale
            var parameter = global::System.Linq.Expressions.Expression.Parameter(entityType.ClrType, "t");
            var property = global::System.Linq.Expressions.Expression.Property(parameter, 
                nameof(global::Majal.ITranslatable<>.Locale));

            // dbContext.CurrentLocale
            var dbContextExpr = global::System.Linq.Expressions.Expression.Constant(dbContext);
            var currentLocale = global::System.Linq.Expressions.Expression.Property(dbContextExpr, 
                nameof(global::Majal.ITranslatableDbContext<>.Locale));

            var body = global::System.Linq.Expressions.Expression.Equal(property, currentLocale);
            var lambda = global::System.Linq.Expressions.Expression.Lambda(body, parameter);

            // Set the query filter
            entityType.SetQueryFilter(MajalQueryFilters.Translation, lambda);
        }
    }
}

/// <summary>Provides EF Core extension methods for working with translatable query filters.</summary>
public static class TranslatableEfCoreExtensions
{
    /// <summary>Returns a queryable that ignores the global translatable locale filter, returning all locales.</summary>
    public static global::System.Linq.IQueryable<TEntity> IgnoreTranslatableFilter<TEntity>(
        this global::System.Linq.IQueryable<TEntity> source)
                 where TEntity : class
    {
        return global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .IgnoreQueryFilters(source, MajalQueryFilters.TranslationOnly);
    }
}
