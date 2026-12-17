using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;

namespace Majal.Generators.ValueObjects;

/// <summary>
/// Emits an EF Core value converter into each <c>[ValueObject&lt;T&gt;]</c>, and one convention that registers them all.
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

        // The convention lists every value object, so it is the one output that needs them all.
        context.RegisterSourceOutput(valueObjects.Collect(), static (spc, all) =>
            FeaturePipeline.AddSource(spc, "ValueObjectExtensions",
                new ValueObjectEfCoreConfigurationTemplate([.. all]).TransformText()));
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

        return new ValueObjectEfCoreData(TypeShape.From(symbol), valueType.ToFullyQualifiedName(), maxLength);
    }
}
