using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;

namespace Majal.Generators.ValueObjects;

/// <summary>
/// Emits an EF Core value converter into each <c>[ValueObject&lt;T&gt;]</c>, and one convention that registers them all
/// (including accessible value objects declared in referenced domain assemblies).
/// </summary>
[Generator]
public sealed class ValueObjectEfCoreGenerator : IIncrementalGenerator
{
    public const string AttributeNamespace = KnownAttributes.Namespace;
    public const string ValueObjectAttributeName = "ValueObjectAttribute";
    public const string GenericAttributeFullName = KnownAttributes.ValueObjectOfT;

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var valueObjects = context.SyntaxProvider
            .ForAttributeWithMetadataName(KnownAttributes.ValueObjectOfT, FeaturePipeline.IsClassOrStruct, Extract)
            .Where(static v => v is not null)
            .Select(static (v, _) => v!.Value)
            .WithTrackingName(System.Runtime.CompilerServices.TrackingNames.Extract);

        context.RegisterSourceOutput(valueObjects, static (spc, data) =>
            FeaturePipeline.AddSource(spc, $"{data.Shape.HintName}.ValueObject.EfCore",
                new ValueObjectEfCoreConverterTemplate { Data = data }.TransformText()));

        var referencedAndRegistry = context.CompilationProvider.Select(static (compilation, ct) =>
        {
            var hasContributor = compilation.GetTypeByMetadataName("Majal.IMajalModelContributor") is not null
                && compilation.GetTypeByMetadataName("Microsoft.Extensions.DependencyInjection.IServiceCollection") is not null;
            var assemblyIdentifier = Events.DomainEventReactionRegistrationGenerator.Identifier(compilation.AssemblyName ?? "App");
            // A referenced assembly that shares its internals already exposes Majal.ValueObjectExtensions here.
            var shadowed = compilation.GetTypesByMetadataName("Majal.ValueObjectExtensions")
                .Any(type => !SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly));
            var shadowSuffix = shadowed
                ? Events.DomainEventReactionRegistrationGenerator.Identifier(compilation.AssemblyName ?? "Assembly")
                : null;
            var referenced = new List<ValueObjectEfCoreData>();

            foreach (var assembly in compilation.SourceModule.ReferencedAssemblySymbols)
            {
                if (!ReferencesMajalTypes(assembly)) continue;
                CollectReferenced(assembly.GlobalNamespace, compilation, referenced, ct);
            }

            referenced.Sort(static (a, b) => string.CompareOrdinal(a.Shape.FullyQualifiedName, b.Shape.FullyQualifiedName));
            return (HasContributor: hasContributor, AssemblyIdentifier: assemblyIdentifier, ShadowSuffix: shadowSuffix, Referenced: new EquatableList<ValueObjectEfCoreData>(referenced));
        });

        // The convention lists every value object, so it is the one output that needs them all.
        context.RegisterSourceOutput(valueObjects.Collect().Combine(referencedAndRegistry), static (spc, pair) =>
        {
            var (local, (hasContributor, assemblyIdentifier, shadowSuffix, referenced)) = pair;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var combined = new List<ValueObjectEfCoreData>();

            foreach (var item in local)
            {
                if (seen.Add(item.Shape.FullyQualifiedName))
                    combined.Add(item);
            }

            foreach (var item in referenced)
            {
                if (seen.Add(item.Shape.FullyQualifiedName))
                    combined.Add(item);
            }

            FeaturePipeline.AddSource(spc, "ValueObjectExtensions",
                new ValueObjectEfCoreConfigurationTemplate(combined.ToArray(), hasContributor, assemblyIdentifier, shadowSuffix).TransformText());
        });
    }

    private static ValueObjectEfCoreData? Extract(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        // The core generator reports records and non-partial declarations; nothing is generated for them here either.
        if (context.TargetSymbol is not INamedTypeSymbol { IsRecord: false } symbol) return null;
        if (PartialDeclarations.FindNonPartial(symbol, ct) is not null) return null;
        for (var current = symbol; current is not null; current = current.ContainingType)
        {
            if (current.IsGenericType) return null; // MJ010
        }

        if (DomainTraitReader.TypeArgument(context.Attributes.FirstOrDefault()) is not { } valueType) return null;

        var maxLength = symbol.GetMembers("MaxLength").OfType<IFieldSymbol>()
            .FirstOrDefault(f => f is { IsConst: true, Type.SpecialType: SpecialType.System_Int32 })?.ConstantValue as int?;

        return new ValueObjectEfCoreData(TypeShape.From(symbol), valueType.ToFullyQualifiedName(), maxLength, IsLocal: true);
    }

    private static bool ReferencesMajalTypes(IAssemblySymbol assembly)
    {
        foreach (var module in assembly.Modules)
        {
            foreach (var referenced in module.ReferencedAssemblies)
            {
                if (string.Equals(referenced.Name, "Majal.Abstractions", StringComparison.Ordinal))
                    return true;
            }
        }

        return false;
    }

    private static void CollectReferenced(
        INamespaceOrTypeSymbol container,
        Compilation compilation,
        List<ValueObjectEfCoreData> results,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        foreach (var member in container.GetMembers())
        {
            switch (member)
            {
                case INamespaceSymbol ns:
                    CollectReferenced(ns, compilation, results, ct);
                    break;
                case INamedTypeSymbol type:
                    if (!compilation.IsSymbolAccessibleWithin(type, compilation.Assembly))
                        break;

                    if (type.TypeKind is TypeKind.Class or TypeKind.Struct &&
                        !type.IsRecord &&
                        !HasGenericInChain(type) &&
                        DomainTraitReader.GetAttribute(type, DomainTraits.ValueObject) is { } attr &&
                        DomainTraitReader.TypeArgument(attr) is { } valueType)
                    {
                        var maxLength = type.GetMembers("MaxLength").OfType<IFieldSymbol>()
                            .FirstOrDefault(f => f is { IsConst: true, Type.SpecialType: SpecialType.System_Int32 })?.ConstantValue as int?;
                        results.Add(new ValueObjectEfCoreData(TypeShape.From(type), valueType.ToFullyQualifiedName(), maxLength, IsLocal: false));
                    }

                    CollectReferenced(type, compilation, results, ct);
                    break;
            }
        }
    }

    private static bool HasGenericInChain(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.ContainingType)
        {
            if (current.IsGenericType) return true;
        }

        return false;
    }
}
