using Majal.Common.Abstractions;
using Majal.Common.Diagnostics;
using Microsoft.CodeAnalysis;

namespace Majal.Generators.Auditables;

/// <summary>Implements <c>IAuditable</c> on <c>[Auditable]</c> entities.</summary>
[Generator]
public sealed class AuditableGenerator : IIncrementalGenerator
{
    public const string AttributeNamespace = KnownAttributes.Namespace;
    public const string AttributeName = nameof(AuditableAttribute);

    public static readonly Feature<TypeShape, bool, TypeShape> Feature = new()
    {
        Attributes = [KnownAttributes.Auditable],
        Suffix = "Auditable",
        Predicate = FeaturePipeline.IsClass,
        Extract = static (context, ct) => Targets.CheckEntityTrait(context, "Auditable", ct),
        Options = static _ => true,
        Resolve = static (shape, _) => shape,
        Shape = static shape => shape,
        Render = static shape => new AuditableTemplate(shape).TransformText()
    };

    public void Initialize(IncrementalGeneratorInitializationContext context) => context.Register(Feature);
}
