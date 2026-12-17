using Microsoft.EntityFrameworkCore;

namespace Majal;

#nullable enable

/// <summary>
/// Gives every unique index of an <see cref="ISoftDeletable"/> entity the filter <c>"DeletedAt" IS NULL</c> (with the
/// column name and quoting of the provider), so that a soft-deleted row no longer holds its name or slug. An index that
/// already has a filter is left alone, and <see cref="MajalIndexBuilderExtensions.IncludeDeleted(global::Microsoft.EntityFrameworkCore.Metadata.Builders.IndexBuilder)"/>
/// keeps deleted rows in one index. Only relational providers have index filters; with others it does nothing.
/// </summary>
public sealed class SoftDeleteUniqueIndexConvention(global::System.IServiceProvider? services = null)
    : global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IModelFinalizingConvention
{
    /// <summary>The annotation <see cref="MajalIndexBuilderExtensions.IncludeDeleted(global::Microsoft.EntityFrameworkCore.Metadata.Builders.IndexBuilder)"/> sets.</summary>
    public const string IncludeDeletedAnnotation = "Majal:IncludeDeleted";

    private const string FilterAnnotation = "Relational:Filter";

    /// <inheritdoc />
    public void ProcessModelFinalizing(
        global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder modelBuilder,
        global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IConventionContext<global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder> context)
    {
        var helper = services?.GetService(typeof(global::Microsoft.EntityFrameworkCore.Storage.ISqlGenerationHelper))
            as global::Microsoft.EntityFrameworkCore.Storage.ISqlGenerationHelper;
        if (helper is null) return;

        foreach (var entityType in modelBuilder.Metadata.GetEntityTypes())
        {
            if (!typeof(ISoftDeletable).IsAssignableFrom(entityType.ClrType)) continue;
            if (entityType.FindProperty(nameof(ISoftDeletable.DeletedAt)) is not { } deletedAt) continue;

            var table = entityType.GetTableName();
            var schema = entityType.GetSchema();
            var column = (table is not null
                ? deletedAt.GetColumnName(global::Microsoft.EntityFrameworkCore.Metadata.StoreObjectIdentifier.Table(table, schema))
                : null)
                ?? deletedAt.GetColumnName()
                ?? deletedAt.Name;
            var filter = helper.DelimitIdentifier(column) + " IS NULL";

            foreach (var index in entityType.GetDeclaredIndexes())
            {
                if (!index.IsUnique) continue;
                if (index.FindAnnotation(IncludeDeletedAnnotation)?.Value is true) continue;
                if (index.FindAnnotation(FilterAnnotation)?.Value is not null) continue;
                index.Builder.HasAnnotation(FilterAnnotation, filter);
            }
        }
    }
}

/// <summary>Index options for Majal's conventions.</summary>
public static class MajalIndexBuilderExtensions
{
    /// <summary>
    /// Keeps soft-deleted rows in this unique index, so that a deleted row still holds its value (an invoice number
    /// that must never be reused, for example). Without it, <see cref="SoftDeleteUniqueIndexConvention"/> filters them out.
    /// </summary>
    public static global::Microsoft.EntityFrameworkCore.Metadata.Builders.IndexBuilder IncludeDeleted(
        this global::Microsoft.EntityFrameworkCore.Metadata.Builders.IndexBuilder indexBuilder)
    {
        if (indexBuilder is null) throw new global::System.ArgumentNullException(nameof(indexBuilder));
        indexBuilder.HasAnnotation(SoftDeleteUniqueIndexConvention.IncludeDeletedAnnotation, true);
        return indexBuilder;
    }

    /// <inheritdoc cref="IncludeDeleted(global::Microsoft.EntityFrameworkCore.Metadata.Builders.IndexBuilder)"/>
    public static global::Microsoft.EntityFrameworkCore.Metadata.Builders.IndexBuilder<TEntity> IncludeDeleted<TEntity>(
        this global::Microsoft.EntityFrameworkCore.Metadata.Builders.IndexBuilder<TEntity> indexBuilder)
    {
        IncludeDeleted((global::Microsoft.EntityFrameworkCore.Metadata.Builders.IndexBuilder)indexBuilder);
        return indexBuilder;
    }
}
