using Majal.Common.Abstractions;
using Majal.Common.Diagnostics;
using Microsoft.CodeAnalysis;

namespace Majal.Generators.SoftDeletables;

/// <summary>Implements <c>ISoftDeletable</c> on <c>[SoftDeletable]</c> entities.</summary>
[Generator]
public sealed class SoftDeletableGenerator : IIncrementalGenerator
{
    public const string AttributeNamespace = KnownAttributes.Namespace;
    public const string AttributeName = nameof(SoftDeletableAttribute);

    public static readonly Feature<TypeShape, bool, TypeShape> Feature = new()
    {
        Attributes = [KnownAttributes.SoftDeletable],
        Suffix = "SoftDeletable",
        Predicate = FeaturePipeline.IsClass,
        Extract = static (context, ct) => Targets.CheckEntityTrait(context, "SoftDeletable", ct),
        Options = static _ => true,
        Resolve = static (shape, _) => shape,
        Shape = static shape => shape,
        Render = static shape => new SoftDeletableTemplate(shape).TransformText()
    };

    public void Initialize(IncrementalGeneratorInitializationContext context) => context.Register(Feature);
}
