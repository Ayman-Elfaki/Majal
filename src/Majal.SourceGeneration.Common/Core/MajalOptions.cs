using Microsoft.CodeAnalysis;

namespace Majal.Common.Abstractions;

/// <summary><c>[assembly: EntityOptions]</c>, with defaults.</summary>
public readonly record struct EntityOptions(
    string DefaultIdType,
    bool IsDefaultIdTypeValueType,
    bool GenerateForeignKeys,
    bool SupportsGuidVersion7);

/// <summary><c>[assembly: AggregateOptions]</c>, with defaults.</summary>
public readonly record struct AggregateOptions(string DefaultDomainEventType);

/// <summary><c>[assembly: TranslatableOptions]</c>. <see cref="SupportedLocales"/> is null when the attribute is absent.</summary>
public readonly record struct TranslatableOptions(
    string? DefaultLocaleType,
    EquatableList<string>? SupportedLocales,
    string? Namespace,
    bool GenerateLocalizedText = true,
    string? RequiredTextException = null);

/// <summary>
/// Every assembly-level Majal option, read once per compilation into one equatable value. Features select the slice
/// they use (<see cref="Feature{TFacts,TOptions,TModel}.Options"/>), so changing one option only re-runs the features
/// that read it.
/// </summary>
public readonly record struct MajalOptions(
    EntityOptions Entity,
    AggregateOptions Aggregate,
    TranslatableOptions Translatable)
{
    public const string DefaultIdType = "global::System.Guid";
    public const string DefaultDomainEventType = "global::Majal.IDomainEvent";

    public static IncrementalValueProvider<MajalOptions> Provider(IncrementalGeneratorInitializationContext context) =>
        context.CompilationProvider.Select(static (compilation, _) => Read(compilation));

    public static MajalOptions Read(Compilation compilation) => new(
        ReadEntity(compilation),
        ReadAggregate(compilation),
        ReadTranslatable(compilation));

    private static AttributeData? AssemblyAttribute(Compilation compilation, string metadataName)
    {
        var type = compilation.GetTypeByMetadataName(metadataName);
        return type is null
            ? null
            : compilation.Assembly.GetAttributes()
                .FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, type));
    }

    private static TypedConstant? Named(AttributeData? attribute, string name)
    {
        if (attribute is null) return null;
        foreach (var argument in attribute.NamedArguments)
        {
            if (argument.Key == name) return argument.Value;
        }

        return null;
    }

    private static EntityOptions ReadEntity(Compilation compilation)
    {
        var attribute = AssemblyAttribute(compilation, KnownAttributes.EntityOptions);
        var idType = Named(attribute, "DefaultIdType")?.Value as ITypeSymbol;

        var guid = compilation.GetTypeByMetadataName("System.Guid");
        var supportsVersion7 = guid?.GetMembers("CreateVersion7")
            .OfType<IMethodSymbol>()
            .Any(m => m.IsStatic && m.Parameters.Length == 0) ?? false;

        return new EntityOptions(
            idType?.ToFullyQualifiedName() ?? DefaultIdType,
            idType?.IsValueType ?? true,
            Named(attribute, "GenerateForeignKeys")?.Value as bool? ?? true,
            supportsVersion7);
    }

    private static AggregateOptions ReadAggregate(Compilation compilation)
    {
        var attribute = AssemblyAttribute(compilation, KnownAttributes.AggregateOptions);
        var eventType = Named(attribute, "DefaultDomainEventType")?.Value as ITypeSymbol;
        return new AggregateOptions(eventType?.ToFullyQualifiedName() ?? DefaultDomainEventType);
    }

    private static TranslatableOptions ReadTranslatable(Compilation compilation)
    {
        var attribute = AssemblyAttribute(compilation, KnownAttributes.TranslatableOptions);
        if (attribute is null) return default;

        string? defaultLocaleType = null;
        string? customNamespace = null;
        var generateLocalizedText = true;
        string? requiredTextException = null;

        foreach (var arg in attribute.NamedArguments)
        {
            if (arg is { Key: "DefaultLocaleType", Value.Value: INamedTypeSymbol type })
                defaultLocaleType = type.ToFullyQualifiedName();
            else if (arg is { Key: "GenerateLocalizedText", Value.Value: bool generate })
                generateLocalizedText = generate;
            else if (arg is { Key: "RequiredTextException", Value.Value: INamedTypeSymbol exception })
                requiredTextException = exception.ToFullyQualifiedName();
            else if (arg is { Key: "Namespace", Value.Value: string ns })
                customNamespace = ns;
        }

        var locales = new List<string>();
        foreach (var arg in attribute.ConstructorArguments)
        {
            if (arg.Kind == TypedConstantKind.Array)
                locales.AddRange(arg.Values.Select(v => v.Value).OfType<string>());
            else if (arg.Value is string s)
                locales.Add(s);
        }

        return new TranslatableOptions(
            defaultLocaleType,
            locales.Count > 0 ? new EquatableList<string>(locales) : null,
            customNamespace,
            generateLocalizedText,
            requiredTextException);
    }
}
