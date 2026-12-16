using System.Text;
using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Majal.Generators.Timelines;

/// <summary>Generates the <see cref="ITimelined"/> members of <see cref="TimelineAttribute"/> classes.</summary>
[Generator]
public sealed class TimelineGenerator : BaseGenerator<TimelineGenerator.TimelineData>
{
    public readonly record struct TimelineData(string TypeName, string RawTypeName, string Namespace, bool IsSealed);

    public const string AttributeNamespace = "Majal";
    public const string AttributeName = nameof(TimelineAttribute);

    private const string FilenameSuffix = ".Timeline.g.cs";

    protected override string AttributeFullName => $"{AttributeNamespace}.{AttributeName}";

    protected override void Generate(SourceProductionContext context, TimelineData data) =>
        context.AddSource($"{data.RawTypeName}{FilenameSuffix}",
            SourceText.From(new TimelineTemplate(data).TransformText(), Encoding.UTF8));

    protected override TimelineData? Transform(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        if (context.TargetSymbol is not INamedTypeSymbol symbol) return null;

        return new TimelineData(
            TypeName: symbol.GetTypeNameWithGenerics(),
            RawTypeName: symbol.Name,
            Namespace: symbol.GetNamespace(),
            IsSealed: symbol.IsSealed);
    }
}
