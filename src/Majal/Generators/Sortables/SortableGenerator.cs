using Majal.Common.Abstractions;
using Majal.Common.Diagnostics;
using Microsoft.CodeAnalysis;

namespace Majal.Generators.Sortables;

/// <summary>Implements <c>ISortable</c> on <c>[Sortable]</c> entities.</summary>
[Generator]
public sealed class SortableGenerator : IIncrementalGenerator
{
    public const string AttributeNamespace = KnownAttributes.Namespace;
    public const string AttributeName = nameof(SortableAttribute);

    public static readonly Feature<TypeShape, bool, TypeShape> Feature = new()
    {
        Attributes = [KnownAttributes.Sortable],
        Suffix = "Sortable",
        Predicate = FeaturePipeline.IsClass,
        Extract = static (context, ct) => Targets.CheckEntityTrait(context, "Sortable", ct),
        Options = static _ => true,
        Resolve = static (shape, _) => shape,
        Shape = static shape => shape,
        Render = static shape => new SortableTemplate(shape).TransformText()
    };

    public void Initialize(IncrementalGeneratorInitializationContext context) => context.Register(Feature);
}
