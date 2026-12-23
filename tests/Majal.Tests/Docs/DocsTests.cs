using System.Collections.Immutable;
using System.Reflection;
using System.Text.RegularExpressions;
using Majal.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Tests.Docs;

/// <summary>
/// The examples in the documentation compile, page by page, and those that say they do not, do not. A page's examples are one
/// program in the namespace <c>Shop</c>, together with those types of <c>Shop.txt</c> that the page does not declare itself.
/// </summary>
/// <remarks>
/// The label of a block says what it is: a file name like <c>[Order.cs]</c> or nothing for code that compiles,
/// <c>[Does not compile]</c> for code with a comment that names the error, and
/// <c>(sketch)</c> after the file name for a part of something that is compiled elsewhere.
/// </remarks>
public sealed partial class DocsTests
{
    private static readonly string Root = FindRoot();

    // Those of a web project, which every page may count on, and Majal's own.
    private const string GlobalUsings = """
        global using System; global using System.Collections.Generic; global using System.IO; global using System.Linq; global using System.Net.Http;
        global using System.Threading; global using System.Threading.Tasks; global using System.Net.Http.Json; global using Microsoft.AspNetCore.Builder;
        global using Microsoft.AspNetCore.Hosting; global using Microsoft.AspNetCore.Http; global using Microsoft.AspNetCore.Routing;
        global using Microsoft.Extensions.Configuration; global using Microsoft.Extensions.DependencyInjection; global using Microsoft.Extensions.Hosting;
        global using Microsoft.Extensions.Logging; global using Majal;
        """;

    private static readonly CSharpParseOptions Parse = new(LanguageVersion.Preview);

    private static readonly Lazy<ImmutableArray<MetadataReference>> References = new(() =>
        [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))]);

    [GeneratedRegex(@"^```csharp(?: \[(?<label>[^\]]*)\])?\s*\n(?<code>.*?)^```", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Blocks();

    [GeneratedRegex(@"^const (?<name>\w+Code) = `(?<code>.*?)`$", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex LandingCode();

    [GeneratedRegex(@"//.*?\b(?<id>(?:MJ|CS)\d{3,4})\b")]
    private static partial Regex ExpectedError();

    [GeneratedRegex(@"\]\((?<link>/[^)#\s]*)")]
    private static partial Regex Links();

    public static TheoryData<string> Pages => [.. Directory.EnumerateFiles(Path.Combine(Root, "docs", "content"), "*.md", SearchOption.AllDirectories)
        .Select(p => Path.GetRelativePath(Path.Combine(Root, "docs", "content"), p).Replace('\\', '/')).Order(StringComparer.Ordinal), "../../Readme.md"];

    [Theory]
    [MemberData(nameof(Pages))]
    public void Examples_do_what_the_page_says(string page)
    {
        var blocks = Blocks().Matches(Read(page)).Select(m => (Label: m.Groups["label"].Value, Code: m.Groups["code"].Value)).Where(b => !b.Label.EndsWith("(sketch)", StringComparison.Ordinal)).ToList();
        string[] good = [.. blocks.Where(b => b.Label != "Does not compile").Select(b => b.Code)];
        string[] types = [.. good.Where(c => !IsProgram(c))], programs = [.. good.Where(IsProgram)];

        foreach (var program in programs.DefaultIfEmpty())
        {
            var problems = Errors(program is null ? types : [.. types, program]);
            Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        }

        foreach (var code in blocks.Where(b => b.Label == "Does not compile").Select(b => b.Code))
        {
            var expected = ExpectedError().Match(code).Groups["id"].Value;
            Assert.True(expected.Length > 0, $"Say which error stops this, in a comment:\n{code}");
            var problems = Errors([.. types, code]);
            Assert.True(problems.Any(p => p.Id == expected), $"Expected {expected} for\n{code}\nbut got\n{string.Join(Environment.NewLine, problems)}");
        }
    }

    [Fact]
    public void The_first_page_shows_code_that_compiles()
    {
        var code = LandingCode().Matches(Read("../app/pages/index.vue")).Select(m => m.Groups["code"].Value.Replace(@"\${", "${")).ToArray();

        Assert.NotEmpty(code);
        Assert.Empty(Errors(code));
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public void Links_lead_somewhere(string page)
    {
        var routes = Pages.Select(p => "/" + string.Join('/', p.Data.Replace(".md", "").Split('/').Select(s => s[(s.IndexOf('.') + 1)..]).Where(s => s != "index"))).ToHashSet();

        Assert.All(Links().Matches(Read(page)).Select(m => m.Groups["link"].Value).Where(l => !l.StartsWith("/llms", StringComparison.Ordinal)), link => Assert.Contains(link, routes));
    }

    [Fact]
    public void Every_rule_is_explained()
    {
        var rules = File.ReadLines(Path.Combine(Root, "src", "Majal.Generators.Sdk", "AnalyzerReleases.Unshipped.md")).Where(l => l.StartsWith("MJ", StringComparison.Ordinal) && !l.Contains("| Hidden |"))
            .Select(l => l.Split('|')[0].Trim());

        var page = Read("5.reference/2.diagnostics.md");
        Assert.All(rules, id => Assert.Matches($@"(?m)^\| `{id}` \|", page));
    }

    [Fact]
    public void Every_attribute_is_listed()
    {
        var page = Read("5.reference/1.attributes.md");
        var attributes = typeof(AggregateAttribute).Assembly.GetExportedTypes().Append(typeof(IncludeAttribute<>))
            .Where(t => typeof(Attribute).IsAssignableFrom(t) && !t.IsAbstract && t.GetCustomAttribute<System.ComponentModel.EditorBrowsableAttribute>() is null);

        Assert.All(attributes, t => Assert.Contains($"`[{t.Name.Split('`')[0].Replace("Attribute", "")}{(t.IsGenericType ? "<" : "")}", page));
    }

    private static IReadOnlyList<Diagnostic> Errors(params string[] blocks)
    {
        var trees = blocks.Select((code, i) => CSharpSyntaxTree.ParseText(InShop(code), Parse, $"Example{i + 1}.cs")).ToList();
        var declared = trees.SelectMany(t => t.GetRoot().DescendantNodes().OfType<BaseTypeDeclarationSyntax>()).Where(d => d.Parent is BaseNamespaceDeclarationSyntax).Select(d => d.Identifier.Text).ToHashSet();
        var shop = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(Root, "tests", "Majal.Tests", "Docs", "Shop.txt")), Parse).GetCompilationUnitRoot();
        shop = shop.RemoveNodes(shop.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Where(d => d.Parent is BaseNamespaceDeclarationSyntax && declared.Contains(d.Identifier.Text)), SyntaxRemoveOptions.KeepNoTrivia)!;

        var compilation = CSharpCompilation.Create("Docs", [CSharpSyntaxTree.ParseText(GlobalUsings, Parse), CSharpSyntaxTree.Create(shop, Parse, "Shop.cs"), .. trees], References.Value,
            new CSharpCompilationOptions(blocks.Any(IsProgram) ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        GeneratorHarness.CreateDriver().RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics, TestContext.Current.CancellationToken);
        var analyzed = output.WithAnalyzers(GeneratorHarness.Analyzers).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken).GetAwaiter().GetResult();
        return [.. diagnostics.Concat(analyzed).Concat(output.GetDiagnostics(TestContext.Current.CancellationToken)).Where(d => d.Severity == DiagnosticSeverity.Error)];
    }

    private static bool IsProgram(string code) => CSharpSyntaxTree.ParseText(code, Parse).GetCompilationUnitRoot().Members.Any(m => m is GlobalStatementSyntax);

    private static string InShop(string code)
    {
        var root = CSharpSyntaxTree.ParseText(code, Parse).GetCompilationUnitRoot();
        if (root.Members.Any(m => m is BaseNamespaceDeclarationSyntax)) return code;
        if (IsProgram(code)) return "using Shop;\n" + code;
        var start = root.Usings.Count == 0 ? 0 : root.Usings.Span.End;
        return $"{code[..start]}\nnamespace Shop;\n{code[start..]}";
    }

    private static string Read(string page) => File.ReadAllText(Path.Combine(Root, "docs", "content", page)).ReplaceLineEndings("\n");

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Majal.slnx"))) return directory.FullName;
        }

        throw new InvalidOperationException("The tests run outside of the repository.");
    }
}
