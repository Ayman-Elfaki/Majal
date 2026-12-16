using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;

namespace Majal.Generators.Sortables;

/// <summary>Emits the EF Core sort-order helpers once a project has at least one <c>[Sortable]</c> entity.</summary>
[Generator]
public sealed class SortableEfCoreGenerator : IIncrementalGenerator
{
    public const string AttributeNamespace = KnownAttributes.Namespace;
    public const string SortableAttributeName = "SortableAttribute";
    public const string AttributeFullName = KnownAttributes.Sortable;

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var anySortable = context.SyntaxProvider
            .ForAttributeWithMetadataName(KnownAttributes.Sortable, FeaturePipeline.IsClass, static (_, _) => true)
            .Collect()
            .Select(static (all, _) => !all.IsDefaultOrEmpty);

        var options = MajalOptions.Provider(context).Select(static (o, _) => o.Sortable);

        context.RegisterSourceOutput(anySortable.Combine(options), static (spc, source) =>
        {
            var (any, sortable) = source;
            if (!any) return;

            FeaturePipeline.AddSource(spc, "SortableExtensions", new SortableEfCoreTemplate(sortable).TransformText());
        });
    }
}
