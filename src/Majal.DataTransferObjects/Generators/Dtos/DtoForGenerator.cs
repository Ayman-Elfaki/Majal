using System.Runtime.CompilerServices;
using Majal.Common.Abstractions;
using Majal.Generators.Dtos.Binding;
using Majal.Generators.Dtos.Planning;
using Microsoft.CodeAnalysis;

namespace Majal.Generators.Dtos;

/// <summary>
/// Generates DTOs for <c>[DtoFor&lt;T&gt;]</c>.
/// <list type="number">
/// <item><b>Extract</b> (per declaration, the only step that reads symbols): the declaration's settings and
/// configuration, and a <see cref="Model.SourcePlan"/> for every domain type it reaches.</item>
/// <item><b>Bind</b> (all declarations, pure): resolves nested types to DTOs (named, declared or generated once next to
/// the root), applies configuration, finds cycles and writes the files.</item>
/// <item><b>Emit</b>: one output per file, cached by its text, so an edit only rewrites the files it changes.</item>
/// </list>
/// </summary>
[Generator]
public sealed class DtoForGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var bound = context.SyntaxProvider
            .ForAttributeWithMetadataName(DtoExtractor.DtoForAttribute, FeaturePipeline.IsClassOrStruct, DtoExtractor.Extract)
            .WithTrackingName(TrackingNames.Extract)
            .Collect()
            .Select(static (units, ct) => DtoBinder.Bind(units, ct))
            .WithTrackingName(TrackingNames.Resolve);

        var files = bound.SelectMany(static (result, _) => result.Files);
        context.RegisterSourceOutput(files, static (spc, file) => FeaturePipeline.AddSource(spc, file.HintName, file.Source));

        var diagnostics = bound.Select(static (result, _) => result.Diagnostics);
        context.RegisterSourceOutput(diagnostics, static (spc, list) =>
        {
            foreach (var diagnostic in list) spc.ReportDiagnostic(diagnostic.ToDiagnostic());
        });
    }
}
