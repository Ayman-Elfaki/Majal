using System.Collections.Immutable;
using Majal.Generators.Aggregates;
using Majal.Generators.Auditables;
using Majal.Generators.Collections;
using Majal.Generators.Entities;
using Majal.Generators.Scopes;
using Majal.Generators.SoftDeletables;
using Majal.Generators.Sortables;
using Majal.Generators.StateMachines;
using Majal.Generators.Timelines;
using Majal.Generators.Translatables;
using Majal.Generators.ValueObjects;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Majal.Tests.Infrastructure;

/// <summary>
/// Runs Majal's generators on a source snippet and compiles the result, so tests can assert on the generated code, on
/// what the generators reported, and on whether the output compiles.
/// </summary>
public static class GeneratorHarness
{
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);

    private static readonly Lazy<ImmutableArray<MetadataReference>> References = new(() =>
    {
        var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p).StartsWith("System.", StringComparison.Ordinal) ||
                        Path.GetFileName(p) is "netstandard.dll" or "mscorlib.dll");

        return [
            ..platform.Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)),
            MetadataReference.CreateFromFile(typeof(EntityAttribute).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(DtoForAttribute<>).Assembly.Location)
        ];
    });

    /// <summary>Per-target generators in the Majal package.</summary>
    public static IIncrementalGenerator[] CoreGenerators() =>
    [
        new EntityGenerator(), new AggregateGenerator(), new AuditableGenerator(), new SoftDeletableGenerator(),
        new SortableGenerator(), new TranslatableGenerator(), new ValueObjectGenerator(), new ScopeKeyGenerator(),
        new StateMachineGenerator(), new TimelineGenerator(), new EncapsulatedGenerator()
    ];

    public static CSharpCompilation Compile(params string[] sources) =>
        CSharpCompilation.Create(
            "Probe",
            sources.Select((s, i) => CSharpSyntaxTree.ParseText(s, ParseOptions, path: $"Source{i}.cs")),
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));

    public static GeneratorDriver CreateDriver(params IIncrementalGenerator[] generators) =>
        CSharpGeneratorDriver.Create(
            generators.Select(GeneratorExtensions.AsSourceGenerator),
            parseOptions: ParseOptions,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None,
                trackIncrementalGeneratorSteps: true));

    public static HarnessResult Run(string source, params IIncrementalGenerator[] generators) =>
        Run([source], generators);

    public static HarnessResult Run(string[] sources, IIncrementalGenerator[] generators, bool efCore, bool dtos) =>
        Run(sources, generators);

    public static HarnessResult Run(string[] sources, params IIncrementalGenerator[] generators)
    {
        if (generators.Length == 0) generators = CoreGenerators();

        var driver = CreateDriver(generators)
            .RunGeneratorsAndUpdateCompilation(Compile(sources), out var output, out var generatorDiagnostics);

        return new HarnessResult(driver, output, generatorDiagnostics);
    }
}

public sealed record HarnessResult(
    GeneratorDriver Driver,
    Compilation Output,
    ImmutableArray<Diagnostic> GeneratorDiagnostics)
{
    public GeneratorDriverRunResult RunResult => Driver.GetRunResult();

    public IEnumerable<SyntaxTree> GeneratedTrees => RunResult.GeneratedTrees;

    /// <summary>Errors in the compilation after the generated code was added.</summary>
    public IReadOnlyList<Diagnostic> CompilationErrors => Output.GetDiagnostics()
        .Where(d => d.Severity == DiagnosticSeverity.Error)
        .ToList();

    public string Generated(string fileNameEnd) =>
        GeneratedTrees.Single(t => t.FilePath.EndsWith(fileNameEnd, StringComparison.Ordinal)).ToString();

    public string Describe() => string.Join(Environment.NewLine,
        GeneratorDiagnostics.Concat(CompilationErrors).Select(d => d.ToString()));
}
