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
        var dbContextExpr = global::System.Linq.Expressions.Expression.Constant(dbContext);
        var currentLocale = global::System.Linq.Expressions.Expression.Property(dbContextExpr,
            nameof(global::Majal.ITranslatableDbContext<>.Locale));

        foreach (var entityType in modelBuilder.Metadata.GetEntityTypes())
        {
            // EF Core only allows query filters on root non-owned entity types.
            if (entityType.BaseType is not null || entityType.IsOwned()) continue;

            var parameter = global::System.Linq.Expressions.Expression.Parameter(entityType.ClrType, "t");
            global::System.Linq.Expressions.Expression? filter = null;

            if (typeof(global::Majal.ITranslatable<TLocale>).IsAssignableFrom(entityType.ClrType))
            {
                var property = global::System.Linq.Expressions.Expression.Property(parameter, nameof(global::Majal.ITranslatable<>.Locale));
                filter = global::System.Linq.Expressions.Expression.Equal(property, currentLocale);
            }
            else
            {
                foreach (var derived in entityType.GetDerivedTypes())
                {
                    if (!typeof(global::Majal.ITranslatable<TLocale>).IsAssignableFrom(derived.ClrType)) continue;
                    if (derived.BaseType is not null && typeof(global::Majal.ITranslatable<TLocale>).IsAssignableFrom(derived.BaseType.ClrType)) continue;

                    var cast = global::System.Linq.Expressions.Expression.Convert(parameter, derived.ClrType);
                    var property = global::System.Linq.Expressions.Expression.Property(cast, nameof(global::Majal.ITranslatable<>.Locale));
                    var clause = global::System.Linq.Expressions.Expression.OrElse(
                        global::System.Linq.Expressions.Expression.Not(global::System.Linq.Expressions.Expression.TypeIs(parameter, derived.ClrType)),
                        global::System.Linq.Expressions.Expression.Equal(property, currentLocale));
                    filter = filter is null ? clause : global::System.Linq.Expressions.Expression.AndAlso(filter, clause);
                }
            }

            if (filter is not null)
                entityType.SetQueryFilter(MajalQueryFilters.Translation, global::System.Linq.Expressions.Expression.Lambda(filter, parameter));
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
