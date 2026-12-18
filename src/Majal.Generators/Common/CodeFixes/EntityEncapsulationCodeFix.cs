using System.Collections.Immutable;
using System.Composition;
using Majal.Common.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majal.Common.CodeFixes;

/// <summary>Makes a public setter of an entity private (MJ017): <c>set</c> becomes <c>private set</c>.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(EntityEncapsulationCodeFix)), Shared]
public sealed class EntityEncapsulationCodeFix : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(EntityEncapsulationAnalyzer.PublicSetterId);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var diagnostic = context.Diagnostics.First();
        if (root?.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true)
                .AncestorsAndSelf().OfType<AccessorDeclarationSyntax>().FirstOrDefault() is not { } accessor)
            return;

        // A required member can't have a setter less visible than its type.
        if (accessor.Parent?.Parent is PropertyDeclarationSyntax property &&
            property.Modifiers.Any(SyntaxKind.RequiredKeyword))
            return;

        context.RegisterCodeFix(
            CodeAction.Create(
                title: $"Make the {accessor.Keyword.ValueText} accessor private",
                createChangedDocument: _ =>
                {
                    var privateKeyword = SyntaxFactory.Token(SyntaxKind.PrivateKeyword)
                        .WithLeadingTrivia(accessor.GetLeadingTrivia())
                        .WithTrailingTrivia(SyntaxFactory.Space);
                    var updated = accessor.WithoutLeadingTrivia()
                        .WithModifiers(SyntaxFactory.TokenList(privateKeyword));
                    return Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(accessor, updated)));
                },
                equivalenceKey: "MakeSetterPrivate"),
            diagnostic);
    }
}
