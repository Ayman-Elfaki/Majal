using System.Collections.Immutable;
using Majal.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Tests.Infrastructure;

/// <summary>
/// Runs Majal's generators and analyzers on a source snippet and compiles the result, so tests can assert on the generated code, on
/// what the generators reported, and on whether the output compiles.
/// </summary>
public static class GeneratorHarness
{
    public const string Usings = "using System; using System.Collections.Generic; using System.Linq; using System.Threading; using System.Threading.Tasks; using Majal;\n";

    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);

    private static readonly Lazy<ImmutableArray<MetadataReference>> References = new(() =>
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is var name && (name.StartsWith("System.", StringComparison.Ordinal) || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) || name is "netstandard.dll" or "Majal.dll" or "Majal.Abstractions.dll"))
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)),
    ]);

    public static IIncrementalGenerator[] Generators() =>
        [new AggregateGenerator(), new ValueObjectGenerator(), new FeatureGenerator(), new ModuleGenerator(), new EntityGenerator(), new RepositoryGenerator(), new WorkflowGenerator()];

    public static ImmutableArray<DiagnosticAnalyzer> Analyzers { get; } = [new DeclarationAnalyzer(), new UsageAnalyzer(), new ModuleBoundaryAnalyzer()];

    public static CSharpCompilation Compile(params string[] sources) =>
        CSharpCompilation.Create("Probe",
            sources.Select((s, i) => CSharpSyntaxTree.ParseText(Usings + s, ParseOptions, path: $"Source{i}.cs")),
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    public static GeneratorDriver CreateDriver() => CSharpGeneratorDriver.Create(
        Generators().Select(GeneratorExtensions.AsSourceGenerator), parseOptions: ParseOptions,
        driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

    public static HarnessResult Run(params string[] sources) => Run([], sources);

    public static HarnessResult Run(MetadataReference[] references, params string[] sources)
    {
        var driver = CreateDriver().RunGeneratorsAndUpdateCompilation(Compile(sources).AddReferences(references), out var output, out var diagnostics);
        // An analyzer that throws reports AD0001, which counts as a problem like any other.
        var analyzed = output.WithAnalyzers(Analyzers).GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
        return new HarnessResult(driver, output, diagnostics, analyzed);
    }
}

public sealed record HarnessResult(GeneratorDriver Driver, Compilation Output, ImmutableArray<Diagnostic> GeneratorDiagnostics, ImmutableArray<Diagnostic> AnalyzerDiagnostics)
{
    public IEnumerable<SyntaxTree> GeneratedTrees => Driver.GetRunResult().GeneratedTrees;

    /// <summary>Errors and warnings after the generated code was added, those of the generators and analyzers included.</summary>
    public IReadOnlyList<Diagnostic> Problems =>
        [.. GeneratorDiagnostics, .. AnalyzerDiagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning), .. Output.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning)];

    public void AssertClean() => Assert.True(Problems.Count == 0, string.Join(Environment.NewLine, Problems));
}
