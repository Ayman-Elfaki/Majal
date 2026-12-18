using System.Collections.Immutable;
using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Common.Analyzers;

/// <summary>
/// Enforces module boundaries declared with <c>[Module]</c> and <c>[ModuleInternal]</c> at compile time:
/// <list type="bullet">
/// <item><c>MJ022</c> (Warning): Cross-module dependency not listed in <c>DependsOn</c> / <c>DependsOnNames</c>.</item>
/// <item><c>MJ023</c> (Error): Cyclic module dependency or unknown module name in <c>DependsOnNames</c>.</item>
/// <item><c>MJ024</c> (Warning): Cross-module reference to an internal namespace or <c>[ModuleInternal]</c> type.</item>
/// <item><c>MJ026</c> (Error): Invalid <c>[Module]</c> declaration (missing namespace, duplicates, non-module <c>DependsOn</c>).</item>
/// </list>
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ModuleBoundaryAnalyzer : DiagnosticAnalyzer
{
    public const string ForbiddenDependencyId = "MJ022";
    public const string CycleOrUnknownDependencyId = "MJ023";
    public const string InternalBoundaryId = "MJ024";
    public const string InvalidDeclarationId = "MJ026";

    private static readonly DiagnosticDescriptor ForbiddenDependencyRule = new(
        id: ForbiddenDependencyId,
        title: "Forbidden cross-module dependency",
        messageFormat: "Module '{0}' cannot depend on module '{1}'; add '{1}' to DependsOn/DependsOnNames or mark '{0}' Unrestricted = true",
        category: "Design",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor CycleOrUnknownRule = new(
        id: CycleOrUnknownDependencyId,
        title: "Invalid module dependency graph",
        messageFormat: "{0}",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    private static readonly DiagnosticDescriptor InternalBoundaryRule = new(
        id: InternalBoundaryId,
        title: "Module internal boundary violation",
        messageFormat: "Module '{0}' cannot reference internal {1} '{2}' of module '{3}'",
        category: "Design",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor InvalidDeclarationRule = new(
        id: InvalidDeclarationId,
        title: "Invalid [Module] declaration",
        messageFormat: "{0}",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(ForbiddenDependencyRule, CycleOrUnknownRule, InternalBoundaryRule, InvalidDeclarationRule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterCompilationStartAction(start =>
        {
            var graph = ModuleGraph.Create(start.Compilation);
            if (graph.Modules.IsEmpty && graph.Errors.IsEmpty) return;

            start.RegisterCompilationEndAction(end =>
            {
                foreach (var error in graph.Errors)
                {
                    var descriptor = error.Kind == ModuleGraphErrorKind.InvalidDeclaration
                        ? InvalidDeclarationRule
                        : CycleOrUnknownRule;
                    end.ReportDiagnostic(Diagnostic.Create(descriptor, error.Location, error.Message));
                }
            });

            if (graph.Modules.IsEmpty) return;

            var assembly = start.Compilation.Assembly;
            start.RegisterSemanticModelAction(semanticContext =>
                AnalyzeSemanticModel(semanticContext, graph, assembly));
        });
    }

    private static void AnalyzeSemanticModel(
        SemanticModelAnalysisContext context,
        ModuleGraph graph,
        IAssemblySymbol currentAssembly)
    {
        var model = context.SemanticModel;
        var root = model.SyntaxTree.GetRoot(context.CancellationToken);

        // Determine the primary module for top-level using directives from the file's namespace declaration.
        var fileNamespace = GetFileNamespace(root);
        var fileModule = graph.FindModuleForNamespace(fileNamespace);

        var reportedUsingModules = new HashSet<string>(StringComparer.Ordinal);
        var reportedUsingInternalNamespaces = new HashSet<string>(StringComparer.Ordinal);

        // 1. Check using directives.
        foreach (var usingDirective in root.DescendantNodes().OfType<UsingDirectiveSyntax>())
        {
            if (usingDirective.Name is null) continue;

            var enclosingNs = GetEnclosingNamespace(usingDirective);
            var sourceModule = enclosingNs is not null
                ? graph.FindModuleForNamespace(enclosingNs)
                : fileModule;
            if (sourceModule is null) continue;

            var symbol = model.GetSymbolInfo(usingDirective.Name, context.CancellationToken).Symbol;
            if (symbol is null) continue;

            if (symbol is INamespaceSymbol targetNsSymbol)
            {
                if (targetNsSymbol.IsGlobalNamespace) continue;
                var targetNs = targetNsSymbol.ToDisplayString();
                var targetModule = graph.FindModuleForNamespace(targetNs);
                if (targetModule is null || ReferenceEquals(targetModule, sourceModule)) continue;

                if (graph.IsInternalNamespace(targetModule, targetNs))
                {
                    reportedUsingInternalNamespaces.Add(targetNs);
                    context.ReportDiagnostic(Diagnostic.Create(
                        InternalBoundaryRule,
                        usingDirective.Name.GetLocation(),
                        sourceModule.Name,
                        "namespace",
                        targetNs,
                        targetModule.Name));
                }
                else if (!graph.CanDependOn(sourceModule, targetModule))
                {
                    reportedUsingModules.Add(targetModule.Name);
                    context.ReportDiagnostic(Diagnostic.Create(
                        ForbiddenDependencyRule,
                        usingDirective.Name.GetLocation(),
                        sourceModule.Name,
                        targetModule.Name));
                }
            }
            else if (symbol is INamedTypeSymbol targetType)
            {
                if (!SymbolEqualityComparer.Default.Equals(targetType.ContainingAssembly, currentAssembly)) continue;
                CheckTypeReference(
                    context,
                    graph,
                    sourceModule,
                    targetType,
                    usingDirective.Name.GetLocation(),
                    reportedUsingModules,
                    reportedUsingInternalNamespaces,
                    fromUsing: true);
            }
        }

        // 2. Check type and member references outside using directives, namespace declarations, and [Module(DependsOn = ...)].
        foreach (var node in root.DescendantNodes())
        {
            if (node is not (IdentifierNameSyntax or GenericNameSyntax)) continue;
            if (ShouldSkipNode(node)) continue;

            // Avoid double-reporting the left side of a qualified name whose full type/namespace is checked on the outer node,
            // and only report the rightmost type/member identifier in a qualified name chain.
            if (node.Parent is QualifiedNameSyntax qn && qn.Left == node) continue;
            if (node.Parent is AliasQualifiedNameSyntax aqn && aqn.Alias == node) continue;

            var enclosingNs = GetEnclosingNamespace(node) ?? fileNamespace;
            var sourceModule = graph.FindModuleForNamespace(enclosingNs);
            if (sourceModule is null) continue;

            var symbol = model.GetSymbolInfo(node, context.CancellationToken).Symbol;
            if (symbol is null) continue;

            var targetType = symbol as INamedTypeSymbol ?? symbol.ContainingType;
            if (targetType is null) continue;
            if (!SymbolEqualityComparer.Default.Equals(targetType.ContainingAssembly, currentAssembly)) continue;

            // Only flag type symbols or static/member accesses through an explicitly named type receiver.
            if (symbol is not INamedTypeSymbol && !IsExplicitTypeMemberAccess(node, symbol)) continue;

            CheckTypeReference(
                context,
                graph,
                sourceModule,
                targetType,
                node.GetLocation(),
                reportedUsingModules,
                reportedUsingInternalNamespaces,
                fromUsing: false);
        }
    }

    private static void CheckTypeReference(
        SemanticModelAnalysisContext context,
        ModuleGraph graph,
        ModuleInfo sourceModule,
        INamedTypeSymbol targetType,
        Location location,
        HashSet<string> reportedUsingModules,
        HashSet<string> reportedUsingInternalNamespaces,
        bool fromUsing)
    {
        if (targetType.ContainingNamespace.IsGlobalNamespace) return;

        var targetNs = targetType.ContainingNamespace.ToDisplayString();
        var targetModule = graph.FindModuleForNamespace(targetNs);
        if (targetModule is null || ReferenceEquals(targetModule, sourceModule)) return;

        if (ModuleGraph.HasModuleInternal(targetType))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                InternalBoundaryRule,
                location,
                sourceModule.Name,
                "type",
                targetType.Name,
                targetModule.Name));
            return;
        }

        if (graph.IsInternalNamespace(targetModule, targetNs))
        {
            if (fromUsing)
            {
                reportedUsingInternalNamespaces.Add(targetNs);
                context.ReportDiagnostic(Diagnostic.Create(
                    InternalBoundaryRule,
                    location,
                    sourceModule.Name,
                    "namespace",
                    targetNs,
                    targetModule.Name));
            }
            else if (!reportedUsingInternalNamespaces.Contains(targetNs))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    InternalBoundaryRule,
                    location,
                    sourceModule.Name,
                    "namespace",
                    targetNs,
                    targetModule.Name));
            }

            return;
        }

        if (!graph.CanDependOn(sourceModule, targetModule))
        {
            if (fromUsing)
            {
                reportedUsingModules.Add(targetModule.Name);
                context.ReportDiagnostic(Diagnostic.Create(
                    ForbiddenDependencyRule,
                    location,
                    sourceModule.Name,
                    targetModule.Name));
            }
            else if (!reportedUsingModules.Contains(targetModule.Name))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    ForbiddenDependencyRule,
                    location,
                    sourceModule.Name,
                    targetModule.Name));
            }
        }
    }

    private static bool IsExplicitTypeMemberAccess(SyntaxNode node, ISymbol symbol)
    {
        if (!symbol.IsStatic) return false;
        if (node.Parent is MemberAccessExpressionSyntax ma && ma.Name == node)
            return true;
        return false;
    }

    private static bool ShouldSkipNode(SyntaxNode node)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            if (current is UsingDirectiveSyntax)
                return true;
            if (current is NamespaceDeclarationSyntax nsDecl && node.SpanStart < nsDecl.OpenBraceToken.SpanStart)
                return true;
            if (current is FileScopedNamespaceDeclarationSyntax fsnDecl && node.SpanStart < fsnDecl.SemicolonToken.SpanStart)
                return true;
            if (current is AttributeArgumentSyntax attrArg && IsModuleDependsOnArgument(attrArg))
                return true;
            if (current is BaseTypeDeclarationSyntax or MemberDeclarationSyntax)
                return false;
        }

        return false;
    }

    private static bool IsModuleDependsOnArgument(AttributeArgumentSyntax attrArg)
    {
        if (attrArg.NameEquals?.Name.Identifier.ValueText != "DependsOn") return false;
        if (attrArg.Parent?.Parent is not AttributeSyntax attr) return false;

        var name = attr.Name.ToString();
        return name is "Module" or "ModuleAttribute" or "Majal.Module" or "Majal.ModuleAttribute"
            or "global::Majal.Module" or "global::Majal.ModuleAttribute";
    }

    private static string? GetFileNamespace(SyntaxNode root)
    {
        foreach (var child in root.ChildNodes())
        {
            if (child is BaseNamespaceDeclarationSyntax nsDecl)
                return nsDecl.Name.ToString();
        }

        return null;
    }

    private static string? GetEnclosingNamespace(SyntaxNode node)
    {
        var parts = new Stack<string>();
        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            if (current is BaseNamespaceDeclarationSyntax nsDecl)
                parts.Push(nsDecl.Name.ToString());
        }

        return parts.Count == 0 ? null : string.Join(".", parts);
    }
}
