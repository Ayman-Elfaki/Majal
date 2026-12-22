using System.Collections.Immutable;
using Majal.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Majal.Tests.Infrastructure;

/// <summary>
/// Runs Majal's generators on a source snippet and compiles the result, so tests can assert on the generated code, on
/// what the generators reported, and on whether the output compiles.
/// </summary>
public static class GeneratorHarness
{
    private const string Usings = "using System; using System.Collections.Generic; using System.Linq; using System.Threading; using System.Threading.Tasks; using Majal;\n";

    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);

    private static readonly Lazy<ImmutableArray<MetadataReference>> References = new(() =>
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is var name && (name.StartsWith("System.", StringComparison.Ordinal) || name is "netstandard.dll" or "Majal.dll" or "Majal.Abstractions.dll"))
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)),
    ]);

    public static IIncrementalGenerator[] Generators() =>
        [new AggregateGenerator(), new ValueObjectGenerator(), new FeatureGenerator(), new ModuleGenerator()];

    public static CSharpCompilation Compile(params string[] sources) =>
        CSharpCompilation.Create("Probe",
            sources.Select((s, i) => CSharpSyntaxTree.ParseText(Usings + s, ParseOptions, path: $"Source{i}.cs")),
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    public static GeneratorDriver CreateDriver() => CSharpGeneratorDriver.Create(
        Generators().Select(GeneratorExtensions.AsSourceGenerator), parseOptions: ParseOptions,
        driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

    public static HarnessResult Run(params string[] sources)
    {
        var driver = CreateDriver().RunGeneratorsAndUpdateCompilation(Compile(sources), out var output, out var diagnostics);
        return new HarnessResult(driver, output, diagnostics);
    }
}

public sealed record HarnessResult(GeneratorDriver Driver, Compilation Output, ImmutableArray<Diagnostic> GeneratorDiagnostics)
{
    public IEnumerable<SyntaxTree> GeneratedTrees => Driver.GetRunResult().GeneratedTrees;

    /// <summary>Errors and warnings after the generated code was added, those of the generators included.</summary>
    public IReadOnlyList<Diagnostic> Problems =>
        [.. GeneratorDiagnostics, .. Output.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning)];

    public void AssertClean() => Assert.True(Problems.Count == 0, string.Join(Environment.NewLine, Problems));
}
