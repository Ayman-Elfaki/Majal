using System.Runtime.CompilerServices;
using System.Text;
using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majal.Generators.Sortables;

[Generator]
public sealed class SortableEfCoreGenerator : IIncrementalGenerator
{
    public const string AttributeNamespace = "Majal";
    public const string SortableAttributeName = "SortableAttribute";
    public const string AttributeFullName = $"{AttributeNamespace}.{SortableAttributeName}";

    private const string OptionsAttributeName = nameof(SortableOptionsAttribute);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var optionsProvider = context.CompilationProvider
            .Select(static (compilation, _) =>
            {
                var batchThreshold = compilation.GetAssemblyDefaultValue<int?>(
                    OptionsAttributeName, nameof(SortableOptionsAttribute.BatchThreshold)) ?? 1000;
                var batchSize = compilation.GetAssemblyDefaultValue<int?>(
                    OptionsAttributeName, nameof(SortableOptionsAttribute.BatchSize)) ?? 1000;

                return new SortableBatchOptions(batchThreshold, batchSize);
            });

        var provider = context.SyntaxProvider
            .ForAttributeWithMetadataName(AttributeFullName, Filter, Transform)
            .WithTrackingName(TrackingNames.InitialExtraction)
            .Where(static m => m is not null)
            .Select(static (m, _) => m!.Value)
            .WithTrackingName(TrackingNames.Transform)
            .Collect()
            .Combine(optionsProvider);

        context.RegisterImplementationSourceOutput(provider, (ctx, source) =>
        {
            var (entitiesData, options) = source;
            SortableEfCoreData[] entities = [..entitiesData];
            if (entities.Length == 0) return;

            var code = new SortableEfCoreTemplate(options).TransformText();
            ctx.AddSource("SortableExtensions.g.cs", SourceText.From(code, Encoding.UTF8));
        });
    }

    private static bool Filter(SyntaxNode node, CancellationToken token) =>
        node is ClassDeclarationSyntax;

    private static SortableEfCoreData? Transform(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        if (context.TargetSymbol is not INamedTypeSymbol classSymbol) return null;

        return new SortableEfCoreData(
            TypeName: classSymbol.GetTypeNameWithGenerics(),
            RawTypeName: classSymbol.Name,
            Namespace: classSymbol.GetNamespace()
        );
    }
}
