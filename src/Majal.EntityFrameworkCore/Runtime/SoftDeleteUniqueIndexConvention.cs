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
    private const string ColumnNameAnnotation = "Relational:ColumnName";

    /// <inheritdoc />
    public void ProcessModelFinalizing(
        global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder modelBuilder,
        global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IConventionContext<global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder> context)
    {
        var delimit = Delimiter();
        if (delimit is null) return;

        foreach (var entityType in modelBuilder.Metadata.GetEntityTypes())
        {
            if (!typeof(ISoftDeletable).IsAssignableFrom(entityType.ClrType)) continue;
            if (entityType.FindProperty(nameof(ISoftDeletable.DeletedAt)) is not { } deletedAt) continue;

            var column = deletedAt.FindAnnotation(ColumnNameAnnotation)?.Value as string ?? deletedAt.Name;
            var filter = delimit(column) + " IS NULL";

            foreach (var index in entityType.GetDeclaredIndexes())
            {
                if (!index.IsUnique) continue;
                if (index.FindAnnotation(IncludeDeletedAnnotation)?.Value is true) continue;
                if (index.FindAnnotation(FilterAnnotation)?.Value is not null) continue;
                index.Builder.HasAnnotation(FilterAnnotation, filter);
            }
        }
    }

    // ISqlGenerationHelper lives in Microsoft.EntityFrameworkCore.Relational, which a project on a non-relational
    // provider does not reference, so it is looked up by name.
    private global::System.Func<string, string>? Delimiter()
    {
        var helperType = global::System.Type.GetType(
            "Microsoft.EntityFrameworkCore.Storage.ISqlGenerationHelper, Microsoft.EntityFrameworkCore.Relational",
            throwOnError: false);
        if (helperType is null || services?.GetService(helperType) is not { } helper) return null;

        var method = helperType.GetMethod("DelimitIdentifier", [typeof(string)]);
        if (method is null) return null;
        return name => (string)method.Invoke(helper, [name])!;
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
