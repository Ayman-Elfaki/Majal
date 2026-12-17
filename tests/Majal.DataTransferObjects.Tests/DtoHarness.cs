using System.Collections.Immutable;
using Majal.Generators.Aggregates;
using Majal.Generators.Auditables;
using Majal.Generators.Dtos;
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

namespace Majal.DataTransferObjects.Tests;

/// <summary>
/// Runs the DTO generator together with every Majal generator (DTOs read members such as <c>Id</c> that those add) and
/// compiles the result.
/// </summary>
internal static class DtoHarness
{
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);

    private static readonly Lazy<ImmutableArray<MetadataReference>> References = new(() =>
    {
        var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p).StartsWith("System.", StringComparison.Ordinal) ||
                        Path.GetFileName(p) is "netstandard.dll" or "mscorlib.dll");

        return
        [
            .. platform.Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)),
            MetadataReference.CreateFromFile(typeof(EntityAttribute).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(DtoForAttribute<>).Assembly.Location)
        ];
    });

    public static IIncrementalGenerator[] Generators() =>
    [
        new EntityGenerator(), new AggregateGenerator(), new AuditableGenerator(), new SoftDeletableGenerator(),
        new SortableGenerator(), new StateMachineGenerator(), new TimelineGenerator(), new TranslatableGenerator(),
        new ValueObjectGenerator(), new ScopeKeyGenerator(), new DtoForGenerator()
    ];

    public static CSharpCompilation Compile(params string[] sources) =>
        CSharpCompilation.Create(
            "DtoTests",
            sources.Select((s, i) => CSharpSyntaxTree.ParseText(s, ParseOptions, path: $"Source{i}.cs")),
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));

    public static GeneratorDriver Driver() =>
        CSharpGeneratorDriver.Create(
            Generators().Select(GeneratorExtensions.AsSourceGenerator),
            parseOptions: ParseOptions,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None,
                trackIncrementalGeneratorSteps: true));

    public static DtoRun Run(params string[] sources)
    {
        var driver = Driver().RunGeneratorsAndUpdateCompilation(Compile(sources), out var output, out var diagnostics);
        return new DtoRun(driver.GetRunResult(), output, diagnostics);
    }
}

internal sealed record DtoRun(GeneratorDriverRunResult Result, Compilation Output, ImmutableArray<Diagnostic> Diagnostics)
{
    public IEnumerable<SyntaxTree> DtoFiles =>
        Result.GeneratedTrees.Where(t => t.FilePath.EndsWith(".Dto.g.cs", StringComparison.Ordinal));

    /// <summary>The DTO file whose hint name ends with <paramref name="name"/> (<c>OrderDto</c>, <c>Api.OrderDto</c>).</summary>
    public string Dto(string name)
    {
        var matches = DtoFiles.Where(t => Path.GetFileName(t.FilePath) == $"{name}.Dto.g.cs" ||
                                          t.FilePath.EndsWith($".{name}.Dto.g.cs", StringComparison.Ordinal)).ToList();
        Assert.True(matches.Count == 1,
            $"Expected one file for '{name}', found {matches.Count}: {string.Join(", ", DtoFiles.Select(t => Path.GetFileName(t.FilePath)))}");
        return matches[0].ToString().Replace("\r\n", "\n");
    }

    public bool HasDto(string name) =>
        DtoFiles.Any(t => Path.GetFileName(t.FilePath) == $"{name}.Dto.g.cs" ||
                          t.FilePath.EndsWith($".{name}.Dto.g.cs", StringComparison.Ordinal));

    public IReadOnlyList<Diagnostic> Errors => Output.GetDiagnostics()
        .Where(d => d.Severity == DiagnosticSeverity.Error)
        .ToList();

    public IReadOnlyList<Diagnostic> Reported(string id) => Diagnostics.Where(d => d.Id == id).ToList();

    /// <summary>Generated code compiles and the generators reported no warning or error.</summary>
    public DtoRun Clean()
    {
        var problems = Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).Concat(Errors).ToList();
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        return this;
    }
}
