using Majal.CodeFixes;
using Majal.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;

namespace Majal.Tests;

/// <summary>Every fix has to leave a program that compiles.</summary>
public sealed class CodeFixTests
{
    [Theory]
    [InlineData("MJ102", "public string Text { get; set; }", "public string Text { get; private init; }")]
    [InlineData("MJ102", "public string Text { get; }", "public string Text { get; private init; }")]
    [InlineData("MJ102", "public string Text { get; init; }", "public string Text { get; private init; }")]
    [InlineData("MJ107", "    public static Decision<Note> Make() => Start.New(NoteId.New());", "    [Factory]\n    public static Decision<Note> Make() => Start.New(NoteId.New());")]
    [InlineData("MJ107", "    public Decision<Note> Change() => Stay(this);", "    [Transition]\n    public Decision<Note> Change() => Stay(this);")]
    [InlineData("MJ201", "private static NoteId None() => default(NoteId);", "private static NoteId None() => NoteId.New();")]
    [InlineData("MJ201", "private static NoteId None() => new NoteId();", "private static NoteId None() => NoteId.New();")]
    public async Task Members_are_fixed(string id, string wrong, string right)
    {
        // An aggregate with the property needs it to start.
        const string note = "namespace Shop;\n[Id] public readonly partial record struct NoteId;\n[Aggregate]\npublic sealed partial record Note\n{\n    public NoteId Id { get; private init; }\nMEMBER\n}\n";
        Assert.Equal(note.Replace("MEMBER", right), await FixAsync(id, note.Replace("MEMBER", wrong)));
    }

    [Theory]
    [InlineData("[Aggregate] public sealed WORDrecord Note { public OrderId Id { get; private init; } }")]
    [InlineData("[Id] public readonly WORDrecord struct NoteId;")]
    [InlineData("[Feature] public static WORDclass List { [Get(\"/x\"), Public] public sealed record Request; [Handle] static int Handle(Request request) => 1; }")]
    public async Task Types_are_made_partial(string type) =>
        Assert.Equal("namespace Shop; " + type.Replace("WORD", "partial "), await FixAsync("MJ150", "namespace Shop; " + type.Replace("WORD", "")));

    [Fact]
    public void Opening_an_endpoint_to_everybody_is_not_one_click() => Assert.DoesNotContain("MJ301", new MajalCodeFixProvider().FixableDiagnosticIds);

    [Theory]
    [InlineData("private string _text = \"\"; public string Text { get => _text; set => _text = value.Trim(); }")]
    [InlineData("public string Text { get; set { field = value.Trim(); } }")]
    public async Task A_setter_with_code_is_left_to_its_author(string property)
    {
        var (_, actions) = await ActionsAsync("MJ102", $"namespace Shop; [Aggregate] public sealed partial record Note {{ public OrderId Id {{ get; private init; }} {property} }}");
        Assert.Empty(actions);
    }

    private static async Task<string> FixAsync(string id, string source)
    {
        var ct = TestContext.Current.CancellationToken;
        var (document, actions) = await ActionsAsync(id, source);
        var change = Assert.IsType<ApplyChangesOperation>(Assert.Single(await Assert.Single(actions).GetOperationsAsync(ct)));
        var fixedSource = (await change.ChangedSolution.GetDocument(document.Id)!.GetTextAsync(ct)).ToString()[GeneratorHarness.Usings.Length..];

        GeneratorHarness.Run(Shop.Domain, fixedSource).AssertClean();
        return fixedSource;
    }

    private static async Task<(Document Document, List<CodeAction> Actions)> ActionsAsync(string id, string source)
    {
        var diagnostic = Assert.Single(GeneratorHarness.Run(Shop.Domain, source).AnalyzerDiagnostics, d => d.Id == id);
        var document = new AdhocWorkspace().AddProject("Probe", LanguageNames.CSharp).AddDocument("Source1.cs", GeneratorHarness.Usings + source);
        var actions = new List<CodeAction>();
        await new MajalCodeFixProvider().RegisterCodeFixesAsync(new CodeFixContext(document, diagnostic, (action, _) => actions.Add(action), TestContext.Current.CancellationToken));
        return (document, actions);
    }
}
