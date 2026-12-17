namespace Majal;

#nullable enable

/// <summary>
/// Limits a string property to the length its type declares as <c>const int Max{Property}Length</c> (for example
/// <c>public const int MaxNameLength = 120;</c> for <c>Name</c>), the same constant the domain's
/// <c>Guard.MaxLength</c> checks and the <c>[DtoFor]</c> DTOs copy into <c>[StringLength]</c>. Configuration wins over it
/// (<c>HasMaxLength</c>, <c>[MaxLength]</c>, <c>[StringLength]</c>).
/// </summary>
public sealed class DeclaredMaxLengthConvention : global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IModelFinalizingConvention
{
    private const global::System.Reflection.BindingFlags Constants =
        global::System.Reflection.BindingFlags.Public | global::System.Reflection.BindingFlags.NonPublic |
        global::System.Reflection.BindingFlags.Static | global::System.Reflection.BindingFlags.FlattenHierarchy;

    /// <inheritdoc />
    public void ProcessModelFinalizing(
        global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder modelBuilder,
        global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IConventionContext<global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder> context)
    {
        foreach (var entityType in modelBuilder.Metadata.GetEntityTypes())
        {
            foreach (var property in entityType.GetDeclaredProperties())
                Apply(entityType.ClrType, property);

            foreach (var complex in entityType.GetDeclaredComplexProperties())
                ApplyComplex(complex.ComplexType);
        }
    }

    /// <summary>The length <paramref name="type"/> declares for <paramref name="propertyName"/>, if any.</summary>
    public static int? DeclaredMaxLength(global::System.Type type, string propertyName)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            var field = current.GetField("Max" + propertyName + "Length", Constants);
            if (field is { IsLiteral: true } && field.FieldType == typeof(int))
                return (int)field.GetRawConstantValue()!;
        }

        return null;
    }

    private static void ApplyComplex(global::Microsoft.EntityFrameworkCore.Metadata.IConventionComplexType complexType)
    {
        foreach (var property in complexType.GetDeclaredProperties())
            Apply(complexType.ClrType, property);

        foreach (var nested in complexType.GetDeclaredComplexProperties())
            ApplyComplex(nested.ComplexType);
    }

    private static void Apply(global::System.Type declaringType, global::Microsoft.EntityFrameworkCore.Metadata.IConventionProperty property)
    {
        if (property.ClrType != typeof(string)) return;
        if (property.PropertyInfo is { } info && global::System.Attribute.IsDefined(info, typeof(ProtectedAttribute), inherit: true)) return;
        if (property.FieldInfo is { } field && global::System.Attribute.IsDefined(field, typeof(ProtectedAttribute), inherit: true)) return;
        if (DeclaredMaxLength(declaringType, property.Name) is { } maxLength)
            property.Builder.HasMaxLength(maxLength);
    }
}
