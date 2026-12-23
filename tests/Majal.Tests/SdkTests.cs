using Lookups;
using Majal.Generators;
using Majal.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Majal.Tests;

/// <summary>A generator that only has the SDK, next to Majal's own.</summary>
public sealed class SdkTests
{
    private const string Module = "namespace Shop; [Module(\"shop\")] public sealed partial class ShopModule;";
    private const string Cities = "namespace Shop.Places; [Lookups.Lookup(\"/cities\")] public static partial class Cities { public static ValueList<string> All { get; } = [\"Khartoum\"]; }";

    private static (GeneratorDriver Driver, Compilation Output, IReadOnlyList<Diagnostic> Problems) Run(params string[] sources)
    {
        var driver = CSharpGeneratorDriver.Create([new LookupGenerator().AsSourceGenerator(), new ModuleGenerator().AsSourceGenerator()], parseOptions: new CSharpParseOptions(LanguageVersion.Preview),
                driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true))
            .RunGeneratorsAndUpdateCompilation(GeneratorHarness.Compile(sources), out var output, out var diagnostics);
        return (driver, output, [.. diagnostics, .. output.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning)]);
    }

    private static string? Contribution(GeneratorDriver driver) => driver.GetRunResult().GeneratedTrees.FirstOrDefault(t => t.FilePath.EndsWith("ShopModule.Lookups.g.cs", StringComparison.Ordinal))?.ToString();

    [Fact]
    public void What_it_finds_becomes_part_of_the_module_that_owns_the_namespace()
    {
        var (driver, _, problems) = Run(Module, Cities, "namespace Other; [Module(\"other\")] public sealed partial class OtherModule;");

        Assert.Empty(problems);
        Assert.Contains("visitor.Endpoint<global::Shop.Places.Cities.Slice>();", Contribution(driver));
        Assert.DoesNotContain(driver.GetRunResult().GeneratedTrees, t => t.FilePath.Contains("OtherModule.Lookups"));
    }

    [Fact]
    public void A_module_without_any_is_left_alone() => Assert.Null(Contribution(Run(Module).Driver));

    [Fact]
    public void Outside_every_module_it_is_an_error() =>
        Assert.Equal("MJ400", Assert.Single(Run(Module, Cities.Replace("Shop.Places", "Elsewhere")).Problems).Id);

    [Fact]
    public void Its_own_rules_are_reported_where_the_mistake_is()
    {
        var problem = Assert.Single(Run(Module, "namespace Shop; [Lookups.Lookup(\"/x\")] public static partial class Bad;").Problems);

        Assert.Equal(("LK001", "Source1.cs"), (problem.Id, problem.Location.GetLineSpan().Path));
    }

    [Fact]
    public void An_edit_elsewhere_writes_nothing_again()
    {
        var (driver, _, _) = Run(Module, Cities, "class Other;");
        var edited = driver.RunGenerators(GeneratorHarness.Compile(Module, Cities, "class Another;"), TestContext.Current.CancellationToken).GetRunResult();

        Assert.All(edited.Results.SelectMany(r => r.TrackedOutputSteps).SelectMany(s => s.Value).SelectMany(s => s.Outputs), o => Assert.Equal(IncrementalStepRunReason.Cached, o.Reason));
    }
}
