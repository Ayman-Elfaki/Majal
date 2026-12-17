using Majal.Common.Abstractions;
using Majal.Common.Diagnostics;
using Microsoft.CodeAnalysis;

namespace Majal.Generators.Timelines;

/// <summary>Generates the <see cref="ITimelined"/> members of <see cref="TimelineAttribute"/> classes.</summary>
[Generator]
public sealed class TimelineGenerator : IIncrementalGenerator
{
    public const string AttributeNamespace = KnownAttributes.Namespace;
    public const string AttributeName = nameof(TimelineAttribute);

    public static readonly Feature<TypeShape, bool, TypeShape> Feature = new()
    {
        Attributes = [$"{AttributeNamespace}.{AttributeName}"],
        Suffix = "Timeline",
        Predicate = FeaturePipeline.IsClass,
        Extract = Extract,
        Options = static _ => true,
        Resolve = static (shape, _) => shape,
        Shape = static shape => shape,
        Render = static shape => new TimelineTemplate(shape).TransformText()
    };

    public void Initialize(IncrementalGeneratorInitializationContext context) => context.Register(Feature);

    private static Extracted<TypeShape> Extract(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        var (symbol, problem) = Targets.Check(context, "Timeline", allowRecords: false, ct);
        if (problem is { } diagnostic) return Extracted<TypeShape>.Report(diagnostic);
        return symbol is null ? Extracted<TypeShape>.Skip : TypeShape.From(symbol);
    }
}
