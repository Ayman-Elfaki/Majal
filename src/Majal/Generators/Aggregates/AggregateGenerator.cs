using Majal.Common.Abstractions;
using Majal.Common.Diagnostics;
using Microsoft.CodeAnalysis;

namespace Majal.Generators.Aggregates;

/// <summary>Implements <c>IAggregate&lt;TEvent&gt;</c> on <c>[Aggregate]</c> entities.</summary>
[Generator]
public sealed class AggregateGenerator : IIncrementalGenerator
{
    /// <param name="DomainEventType">The event type from <c>[Aggregate&lt;TEvent&gt;]</c>; null to use the default.</param>
    public readonly record struct AggregateFacts(TypeShape Shape, string? DomainEventType);

    public readonly record struct AggregateModel(TypeShape Shape, string DomainEventType);

    public const string AttributeNamespace = KnownAttributes.Namespace;
    public const string AttributeName = nameof(AggregateAttribute);

    public static readonly Feature<AggregateFacts, AggregateOptions, AggregateModel> Feature = new()
    {
        Attributes = [KnownAttributes.Aggregate, KnownAttributes.AggregateOfT],
        Suffix = "Aggregate",
        Predicate = FeaturePipeline.IsClass,
        Extract = Extract,
        Options = static o => o.Aggregate,
        Resolve = static (facts, options) =>
            new AggregateModel(facts.Shape, facts.DomainEventType ?? options.DefaultDomainEventType),
        Shape = static model => model.Shape,
        Render = static model => new AggregateTemplate(model).TransformText()
    };

    public void Initialize(IncrementalGeneratorInitializationContext context) => context.Register(Feature);

    private static Extracted<AggregateFacts> Extract(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        var shape = Targets.CheckEntityTrait(context, "Aggregate", ct);
        if (shape.Model is not { } s) return shape.Select(_ => default(AggregateFacts));

        var eventType = DomainTraitReader.TypeArgument(context.Attributes.FirstOrDefault());
        return new AggregateFacts(s, eventType?.ToFullyQualifiedName());
    }
}
