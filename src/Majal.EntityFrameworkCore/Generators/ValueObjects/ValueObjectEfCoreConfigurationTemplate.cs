using Majal.Common.Abstractions;
using static Majal.EntityFrameworkCore.Common.EfCoreConstants;

namespace Majal.Generators.ValueObjects;

public sealed class ValueObjectEfCoreConfigurationTemplate(ValueObjectEfCoreData[] valueObjects) : BaseTemplate
{
    public override string TransformText()
    {
        Clear();
        WriteFileHeader();
        WriteLines("""
            namespace Majal;

            /// <summary>Provides EF Core model-configuration extensions for source-generated value objects.</summary>
            """);

        using (Block("public static class ValueObjectExtensions"))
        {
            WriteLine("/// <summary>Registers EF Core scalar-property conventions (conversion and max-length) for all value objects in this assembly.</summary>");
            using (Block($"public static void RegisterValueObjectsConventions(this {EfCoreNamespace}.ModelConfigurationBuilder config)"))
            {
                foreach (var valueObject in valueObjects)
                {
                    var type = valueObject.Shape.FullyQualifiedName;
                    var maxLength = valueObject is { MaxLength: { } length, GenericType: "string" }
                        ? $"\n    .HaveMaxLength({length})"
                        : "";

                    WriteLines($"""
                        config.Properties<{type}>(){maxLength}
                            .HaveConversion<{type}.{ValueObjectEfCoreConverterTemplate.EfCoreValueConverterTypeName}>();

                        """);
                }
            }
        }

        return ToString();
    }
}
