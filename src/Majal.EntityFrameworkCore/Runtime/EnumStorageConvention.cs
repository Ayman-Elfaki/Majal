namespace Majal;

#nullable enable

/// <summary>
/// Stores enum properties as their member names: a string column as wide as the longest member name. Configuration
/// wins over it (an explicit <c>HasConversion</c> or <c>HasMaxLength</c>), and it leaves alone <c>[Flags]</c> enums,
/// enums marked <see cref="StoredAsNumberAttribute"/> (on the enum or the property), and properties that already have
/// a value converter, such as value objects.
/// </summary>
public sealed class EnumStorageConvention : global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IModelFinalizingConvention
{
    /// <inheritdoc />
    public void ProcessModelFinalizing(
        global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder modelBuilder,
        global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IConventionContext<global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder> context)
    {
        foreach (var entityType in modelBuilder.Metadata.GetEntityTypes())
        {
            foreach (var property in entityType.GetDeclaredProperties())
                Apply(property);

            foreach (var complex in entityType.GetDeclaredComplexProperties())
                ApplyComplex(complex.ComplexType);
        }
    }

    private static void ApplyComplex(global::Microsoft.EntityFrameworkCore.Metadata.IConventionComplexType complexType)
    {
        foreach (var property in complexType.GetDeclaredProperties())
            Apply(property);

        foreach (var nested in complexType.GetDeclaredComplexProperties())
            ApplyComplex(nested.ComplexType);
    }

    private static void Apply(global::Microsoft.EntityFrameworkCore.Metadata.IConventionProperty property)
    {
        var clrType = property.ClrType;
        var enumType = global::System.Nullable.GetUnderlyingType(clrType) ?? clrType;
        if (!enumType.IsEnum) return;
        if (global::System.Attribute.IsDefined(enumType, typeof(global::System.FlagsAttribute))) return;
        if (global::System.Attribute.IsDefined(enumType, typeof(StoredAsNumberAttribute))) return;
        if (property.PropertyInfo is { } info && global::System.Attribute.IsDefined(info, typeof(StoredAsNumberAttribute))) return;
        if (property.FieldInfo is { } field && global::System.Attribute.IsDefined(field, typeof(StoredAsNumberAttribute))) return;
        if (property.GetValueConverter() is not null || property.GetProviderClrType() is not null) return;

        if (property.Builder.HasConversion(typeof(string)) is null) return;

        var width = 1;
        foreach (var name in global::System.Enum.GetNames(enumType))
            width = global::System.Math.Max(width, name.Length);
        property.Builder.HasMaxLength(width);
    }
}
