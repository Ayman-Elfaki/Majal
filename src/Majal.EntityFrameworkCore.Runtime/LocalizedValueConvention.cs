namespace Majal;

#nullable enable

/// <summary>
/// Maps every property of an <see cref="ILocalizedValue"/> type (the generated <c>LocalizedText</c>,
/// <c>OptionalLocalizedText</c> and <c>Localized&lt;T&gt;</c>) as a complex property stored in one JSON column named
/// after the property, so <c>builder.ComplexProperty(x => x.Name, c => c.ToJson())</c> is no longer needed. Explicit
/// configuration wins: <c>ComplexProperty(...)</c> without <c>ToJson</c> keeps the values in separate columns, and
/// <c>Ignore(...)</c> leaves the property unmapped.
/// </summary>
public sealed class LocalizedValueConvention :
    global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IEntityTypeAddedConvention,
    global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IComplexPropertyAddedConvention,
    global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IModelFinalizingConvention
{
    private const global::System.Reflection.BindingFlags DeclaredInstance =
        global::System.Reflection.BindingFlags.Public | global::System.Reflection.BindingFlags.NonPublic |
        global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.DeclaredOnly;

    private const string ByConvention = "Majal:LocalizedValueJson";

    /// <summary>Whether <paramref name="type"/> is one of the generated per-locale value types.</summary>
    public static bool IsLocalizedValue(global::System.Type type) => typeof(ILocalizedValue).IsAssignableFrom(type);

    /// <inheritdoc />
    public void ProcessEntityTypeAdded(
        global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionEntityTypeBuilder entityTypeBuilder,
        global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IConventionContext<global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionEntityTypeBuilder> context)
    {
        var entityType = entityTypeBuilder.Metadata;
        if (IsLocalizedValue(entityType.ClrType))
        {
            // Navigation discovery took the value for an entity; it is a value stored on its owner.
            entityTypeBuilder.ModelBuilder.HasNoEntityType(entityType);
            context.StopProcessing();
            return;
        }

        if (entityType.HasSharedClrType) return;
        MapMembers(entityTypeBuilder, entityType.ClrType);
    }

    /// <inheritdoc />
    public void ProcessComplexPropertyAdded(
        global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionComplexPropertyBuilder propertyBuilder,
        global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IConventionContext<global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionComplexPropertyBuilder> context)
    {
        var complexType = propertyBuilder.Metadata.ComplexType;
        if (IsLocalizedValue(complexType.ClrType)) return;
        MapMembers(complexType.Builder, complexType.ClrType);
    }

    /// <inheritdoc />
    public void ProcessModelFinalizing(
        global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder modelBuilder,
        global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IConventionContext<global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder> context)
    {
        foreach (var entityType in modelBuilder.Metadata.GetEntityTypes())
        foreach (var complex in entityType.GetDeclaredComplexProperties())
        {
            StoreAsJson(complex);
            Unmark(complex);
        }
    }

    // The marker only tells this convention which complex properties it added. Removed once used, so it never reaches
    // the model that migrations snapshot (it would show up as a model change in the next migration).
    private static void Unmark(global::Microsoft.EntityFrameworkCore.Metadata.IConventionComplexProperty complex)
    {
        complex.RemoveAnnotation(ByConvention);
        foreach (var nested in complex.ComplexType.GetDeclaredComplexProperties())
            Unmark(nested);
    }

    private static void MapMembers(
        global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionTypeBaseBuilder builder,
        global::System.Type clrType)
    {
        foreach (var property in clrType.GetProperties(DeclaredInstance))
        {
            if (property.GetIndexParameters().Length > 0 || !IsLocalizedValue(property.PropertyType)) continue;
            if (builder.Metadata.IsIgnored(property.Name)) continue;

            var complex = builder.ComplexProperty(property, complexType: null, fromDataAnnotation: false);
            complex?.Metadata.SetAnnotation(ByConvention, true);
        }
    }

    private static void StoreAsJson(global::Microsoft.EntityFrameworkCore.Metadata.IConventionComplexProperty complex)
    {
        if (!IsLocalizedValue(complex.ComplexType.ClrType) || complex.FindAnnotation(ByConvention) is null) return;

        // ToJson(), ComplexProperty(...) configured explicitly and a column already set all win.
        var complexType = complex.ComplexType;
        if (complex.GetConfigurationSource() == global::Microsoft.EntityFrameworkCore.Metadata.ConfigurationSource.Explicit) return;
        if (global::Microsoft.EntityFrameworkCore.RelationalTypeBaseExtensions.GetContainerColumnName(complexType) is not null) return;
        global::Microsoft.EntityFrameworkCore.RelationalTypeBaseExtensions.SetContainerColumnName(complexType, complex.Name);
    }
}
