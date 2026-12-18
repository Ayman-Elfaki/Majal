using Majal.Common.Abstractions;
using static Majal.EntityFrameworkCore.Common.EfCoreConstants;

namespace Majal.Generators.ValueObjects;

public sealed class ValueObjectEfCoreConfigurationTemplate(
    ValueObjectEfCoreData[] valueObjects,
    bool hasContributor = false,
    string assemblyIdentifier = "App",
    string? shadowSuffix = null) : BaseTemplate
{
    public override string TransformText()
    {
        Clear();
        WriteFileHeader();
        WriteLines("""
            namespace Majal;

            /// <summary>Provides EF Core model-configuration extensions for source-generated value objects.</summary>
            """);

        // A project that can already see another assembly's Majal.ValueObjectExtensions (InternalsVisibleTo) gets its
        // own uniquely named class whose method is not an extension, so neither the type nor the call is ambiguous;
        // its value objects still register through DI via Add<Assembly>MajalValueObjects().
        var className = shadowSuffix is null ? "ValueObjectExtensions" : $"ValueObjectExtensions_{shadowSuffix}";
        var thisModifier = shadowSuffix is null ? "this " : "";

        using (Block($"internal static class {className}"))
        {
            WriteLine("/// <summary>Registers EF Core scalar-property conventions (conversion and max-length) for all accessible value objects.</summary>");
            using (Block($"public static void RegisterValueObjectsConventions({thisModifier}{EfCoreNamespace}.ModelConfigurationBuilder config)"))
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

        if (hasContributor)
        {
            WriteLines($$"""

                /// <summary>Registers this assembly's <see cref="global::Majal.IMajalModelContributor"/> for value objects.</summary>
                public static class {{assemblyIdentifier}}MajalValueObjects
                {
                    /// <summary>Registers value-object EF Core conventions from this assembly through dependency injection.</summary>
                    public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection Add{{assemblyIdentifier}}MajalValueObjects(
                        this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)
                    {
                        if (services is null) throw new global::System.ArgumentNullException(nameof(services));
                        return global::Majal.MajalModelContributorServiceCollectionExtensions.AddMajalModelContributor<ValueObjectModelContributor>(services);
                    }

                    private sealed class ValueObjectModelContributor : global::Majal.IMajalModelContributor
                    {
                        public void ConfigureConventions(
                            {{EfCoreNamespace}}.ModelConfigurationBuilder configurationBuilder,
                            global::System.IServiceProvider? services) =>
                            {{className}}.RegisterValueObjectsConventions(configurationBuilder);
                    }
                }
                """);
        }

        return ToString();
    }
}
