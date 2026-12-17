using Majal.Common.Abstractions;
using static Majal.EntityFrameworkCore.Common.EfCoreConstants;

namespace Majal.Generators.ValueObjects;

public sealed class ValueObjectEfCoreConfigurationTemplate(ValueObjectEfCoreData[] valueObjects, bool hasRegistry = false) : BaseTemplate
{
    public override string TransformText()
    {
        Clear();
        WriteFileHeader();
        WriteLines("""
            namespace Majal;

            /// <summary>Provides EF Core model-configuration extensions for source-generated value objects.</summary>
            """);

        using (Block("internal static class ValueObjectExtensions"))
        {
            if (hasRegistry)
            {
                WriteLines("""
                    [global::System.Runtime.CompilerServices.ModuleInitializer]
                    internal static void Register()
                    {
                        global::Majal.MajalEfCoreRegistry.RegisterValueObjects(
                            typeof(ValueObjectExtensions).Assembly.FullName ?? "Majal.ValueObjects",
                            RegisterValueObjectsConventions);
                    }

                    """);
            }

            WriteLine("/// <summary>Registers EF Core scalar-property conventions (conversion and max-length) for all accessible value objects.</summary>");
            using (Block($"public static void RegisterValueObjectsConventions(this {EfCoreNamespace}.ModelConfigurationBuilder config)"))
            {
                for (var i = 0; i < valueObjects.Length; i++)
                {
                    var valueObject = valueObjects[i];
                    var type = valueObject.Shape.FullyQualifiedName;
                    var maxLength = valueObject is { MaxLength: { } length, GenericType: "string" }
                        ? $"\n    .HaveMaxLength({length})"
                        : "";
                    var converter = valueObject.IsLocal
                        ? $"{type}.{ValueObjectEfCoreConverterTemplate.EfCoreValueConverterTypeName}"
                        : $"ExternalValueObjectConverter{i}";

                    WriteLines($"""
                        config.Properties<{type}>(){maxLength}
                            .HaveConversion<{converter}>();

                        """);
                }
            }

            for (var i = 0; i < valueObjects.Length; i++)
            {
                var valueObject = valueObjects[i];
                if (valueObject.IsLocal) continue;
                var type = valueObject.Shape.FullyQualifiedName;
                WriteLines($$"""

                    private sealed class ExternalValueObjectConverter{{i}}()
                        : {{EfCoreNamespace}}.Storage.ValueConversion.ValueConverter<{{type}}, {{valueObject.GenericType}}>(
                            v => v.Value,
                            v => {{type}}.Create(v));
                    """);
            }
        }

        return ToString();
    }
}
