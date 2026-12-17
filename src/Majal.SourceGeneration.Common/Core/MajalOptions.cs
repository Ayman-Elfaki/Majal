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

/// <summary><c>[assembly: SortableOptions]</c>, with defaults.</summary>
public readonly record struct SortableOptions(int BatchThreshold, int BatchSize);

/// <summary><c>[assembly: TranslatableOptions]</c>. <see cref="SupportedLocales"/> is null when the attribute is absent.</summary>
public readonly record struct TranslatableOptions(
    string? DefaultLocaleType,
    EquatableList<string>? SupportedLocales,
    string? Namespace,
    string? ExceptionType = null,
    bool ExceptionHasStringConstructor = true,
    bool GenerateLocalizedText = true);

/// <summary>
/// Every assembly-level Majal option, read once per compilation into one equatable value. Features select the slice
/// they use (<see cref="Feature{TFacts,TOptions,TModel}.Options"/>), so changing one option only re-runs the features
/// that read it.
/// </summary>
public readonly record struct MajalOptions(
    EntityOptions Entity,
    AggregateOptions Aggregate,
    SortableOptions Sortable,
    TranslatableOptions Translatable)
{
    public const string DefaultIdType = "global::System.Guid";
    public const string DefaultDomainEventType = "global::Majal.IDomainEvent";

    public static IncrementalValueProvider<MajalOptions> Provider(IncrementalGeneratorInitializationContext context) =>
        context.CompilationProvider.Select(static (compilation, _) => Read(compilation));

    public static MajalOptions Read(Compilation compilation) => new(
        ReadEntity(compilation),
        ReadAggregate(compilation),
        ReadSortable(compilation),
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

    private static SortableOptions ReadSortable(Compilation compilation)
    {
        var attribute = AssemblyAttribute(compilation, KnownAttributes.SortableOptions);
        return new SortableOptions(
            Named(attribute, "BatchThreshold")?.Value as int? ?? 1000,
            Named(attribute, "BatchSize")?.Value as int? ?? 1000);
    }

    private static TranslatableOptions ReadTranslatable(Compilation compilation)
    {
        var attribute = AssemblyAttribute(compilation, KnownAttributes.TranslatableOptions);
        if (attribute is null) return default;

        string? defaultLocaleType = null;
        string[]? locales = null;
        string? customNamespace = null;
        string? exceptionType = null;
        var exceptionHasStringConstructor = true;
        var generateLocalizedText = true;

        var exceptionBaseSymbol = compilation.GetTypeByMetadataName("System.Exception");

        foreach (var arg in attribute.NamedArguments)
        {
            if (arg is { Key: "DefaultLocaleType", Value.Value: INamedTypeSymbol type })
            {
                defaultLocaleType = type.ToFullyQualifiedName();
            }
            else if (arg is { Key: "ExceptionType" or "CustomExceptionType", Value.Value: INamedTypeSymbol exType })
            {
                exceptionType = exType.ToFullyQualifiedName();
                exceptionHasStringConstructor = HasStringConstructor(exType);
            }
            else if (arg is { Key: "GenerateLocalizedText", Value.Value: bool generate })
            {
                generateLocalizedText = generate;
            }
            else if (arg is { Key: "SupportedLocales", Value.Kind: TypedConstantKind.Array })
            {
                locales = arg.Value.Values.Where(v => v.Value is string).Select(v => (string)v.Value!).ToArray();
            }
            else if (arg is { Key: "Namespace", Value.Value: string ns })
            {
                customNamespace = ns;
            }
        }

        var positional = new List<string>();
        foreach (var arg in attribute.ConstructorArguments)
        {
            if (arg.Kind == TypedConstantKind.Array)
            {
                positional.AddRange(arg.Values.Select(v => v.Value).OfType<string>());
            }
            else if (arg is { Kind: TypedConstantKind.Type, Value: INamedTypeSymbol typeSymbol })
            {
                if (exceptionBaseSymbol is not null &&
                    (SymbolEqualityComparer.Default.Equals(typeSymbol, exceptionBaseSymbol) ||
                     typeSymbol.IsSymbolDerivedFrom(exceptionBaseSymbol)))
                {
                    if (exceptionType is null)
                    {
                        exceptionType = typeSymbol.ToFullyQualifiedName();
                        exceptionHasStringConstructor = HasStringConstructor(typeSymbol);
                    }
                }
                else
                {
                    defaultLocaleType ??= typeSymbol.ToFullyQualifiedName();
                }
            }
            else if (arg.Value is string s)
            {
                positional.Add(s);
            }
        }

        if (locales is null && positional.Count > 0) locales = [.. positional];

        return new TranslatableOptions(
            defaultLocaleType,
            locales is not null ? new EquatableList<string>(locales) : null,
            customNamespace,
            exceptionType,
            exceptionHasStringConstructor,
            generateLocalizedText);

        static bool HasStringConstructor(INamedTypeSymbol type) => type.Constructors.Any(c =>
            c.DeclaredAccessibility == Accessibility.Public &&
            c.Parameters.Length >= 1 &&
            c.Parameters[0].Type.SpecialType == SpecialType.System_String &&
            c.Parameters.Skip(1).All(p => p.IsOptional));
    }
}
