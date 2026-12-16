using System.Runtime.CompilerServices;
using System.Text;
using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Majal.Generators.Sortables;

[Generator]
public sealed class SortableGenerator : BaseGenerator<SortableGenerator.SortableData>
{
    public readonly record struct SortableData
    {
        public string TypeName { get; }
        public string RawTypeName { get; }
        
        public string Namespace { get; }
        public EquatableList<string> Properties { get; }

        public SortableData(string typeName, string @namespace, string[] properties, string rawTypeName)
        {
            TypeName = typeName;
            Namespace = @namespace;
            RawTypeName = rawTypeName;
            Properties = new EquatableList<string>(properties);
        }
    }

    public const string AttributeNamespace = "Majal";
    public const string AttributeName = nameof(SortableAttribute);

    private const string EntityAttributeName = "EntityAttribute";
    private const string FilenameSuffix = ".Sortable.g.cs";
    protected override string AttributeFullName => $"{AttributeNamespace}.{AttributeName}";

    public override void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var provider = context.SyntaxProvider
            .ForAttributeWithMetadataName(AttributeFullName, Filter, Transform)
            .WithTrackingName(TrackingNames.InitialExtraction)
            .Where(static m => m is not null)
            .Select(static (m, _) => m!.Value)
            .WithTrackingName(TrackingNames.Transform)
            .Collect();

        context.RegisterImplementationSourceOutput(provider, (productionContext, source) =>
        {
            SortableData[] entities = [..source];

            foreach (var data in entities)
            {
                var template = new SortableTemplate { Data = data };
                var code = template.TransformText();
                productionContext.AddSource($"{data.RawTypeName}{FilenameSuffix}", SourceText.From(code, Encoding.UTF8));
            }
        });
    }

    protected override SortableData? Transform(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        if (context.TargetSymbol is not INamedTypeSymbol classSymbol) return null;

        var hasEntityAttribute = classSymbol.GetAttributes()
            .Any(a =>
                a.AttributeClass is { Name: EntityAttributeName } &&
                a.AttributeClass.ContainingNamespace.ToDisplayString() == AttributeNamespace
            );

        if (!hasEntityAttribute) return null;

        return new SortableData(
            typeName: classSymbol.GetTypeNameWithGenerics(),
            rawTypeName: classSymbol.Name,
            @namespace: classSymbol.GetNamespace(),
            properties: classSymbol.GetPropertyNames()
        );
    }
}