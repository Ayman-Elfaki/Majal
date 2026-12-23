using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majal.CodeFixes;

/// <summary>
/// Fixes the mistakes that have one right answer. An unguarded endpoint is not among them: a click must not open it to
/// everybody.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp), Shared]
public sealed class MajalCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ["MJ102", "MJ107", "MJ150", "MJ201"];

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        if (await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false) is not { } root) return;
        foreach (var diagnostic in context.Diagnostics)
        {
            var node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
            if (Fix(diagnostic.Id, node) is not var (title, change)) continue;
            context.RegisterCodeFix(CodeAction.Create(title, async ct =>
                context.Document.WithText((await context.Document.GetTextAsync(ct).ConfigureAwait(false)).WithChanges(change)), diagnostic.Id), diagnostic);
        }
    }

    private static (string Title, TextChange Change)? Fix(string id, SyntaxNode node)
    {
        switch (id)
        {
            case "MJ102" when node.FirstAncestorOrSelf<PropertyDeclarationSyntax>() is { AccessorList: { } accessors }
                              && accessors.Accessors.All(a => a.Body is null && a.ExpressionBody is null):
                return ("Let only transitions set it", new TextChange(accessors.Span, "{ get; private init; }"));
            case "MJ107" when node.FirstAncestorOrSelf<MethodDeclarationSyntax>() is { } method:
                var marker = method.Modifiers.Any(SyntaxKind.StaticKeyword) ? "[Factory]" : "[Transition]";
                return ($"Mark it {marker}", Insert(FirstToken(method), marker + NewLine(method)));
            case "MJ150" when node.FirstAncestorOrSelf<TypeDeclarationSyntax>() is { } type:
                return ("Make it partial", Insert(type.Keyword, "partial "));
            case "MJ201" when node.FirstAncestorOrSelf<ExpressionSyntax>() is { } empty && TypeOf(empty) is { } name:
                return ($"Use {name}.New()", new TextChange(empty.Span, $"{name}.New()"));
            default:
                return null;
        }
    }

    private static SyntaxToken FirstToken(MethodDeclarationSyntax method) =>
        method.Modifiers.Count > 0 ? method.Modifiers[0] : method.ReturnType.GetFirstToken();

    /// <summary>Puts the marker on a line of its own when the method starts one.</summary>
    private static string NewLine(MethodDeclarationSyntax method)
    {
        var indent = FirstToken(method).LeadingTrivia.LastOrDefault(t => t.IsKind(SyntaxKind.WhitespaceTrivia)).ToString();
        var text = method.SyntaxTree.GetText();
        var line = text.Lines.GetLineFromPosition(FirstToken(method).SpanStart);
        if (text.ToString(TextSpan.FromBounds(line.Start, FirstToken(method).SpanStart)).Trim().Length > 0) return " ";
        var end = text.ToString(TextSpan.FromBounds(line.End, line.EndIncludingLineBreak));
        return (end.Length == 0 ? "\n" : end) + indent;
    }

    private static TextChange Insert(SyntaxToken before, string text) => new(new TextSpan(before.SpanStart, 0), text);

    /// <summary>The id type as written; a bare <c>default</c> does not name one.</summary>
    private static string? TypeOf(ExpressionSyntax expression) => expression switch
    {
        DefaultExpressionSyntax value => value.Type.ToString(),
        ObjectCreationExpressionSyntax creation => creation.Type.ToString(),
        _ => null,
    };
}
