using System.Collections.Immutable;
using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Generators;

/// <summary>
/// Keeps modules apart: one uses another only when it says so, and only what the other exposes. Types outside every module,
/// like the host and shared values, may use everything and be used by everyone.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ModuleBoundaryAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [MajalDiagnostics.UndeclaredDependency, MajalDiagnostics.NotExposed, MajalDiagnostics.DependencyCycle];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterCompilationStartAction(start =>
        {
            var modules = Modules.Of(start.Compilation);
            if (modules.All.Count == 0) return;
            start.RegisterSymbolAction(c => CheckCycle(c, (INamedTypeSymbol)c.Symbol), SymbolKind.NamedType);
            if (modules.All.Count > 1) start.RegisterSyntaxNodeAction(c => CheckName(c, modules), SyntaxKind.IdentifierName, SyntaxKind.GenericName);
        });
    }

    /// <summary>Whether other modules may use a type. A generated row never says so, so rows stay inside.</summary>
    public static bool IsExposed(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.ContainingType)
        {
            if (current.HasMajalAttribute("ExposedAttribute")) return true;
        }

        return false;
    }

    private static void CheckCycle(SymbolAnalysisContext context, INamedTypeSymbol type)
    {
        if (!type.HasMajalAttribute("ModuleAttribute")) return;
        var path = PathTo(type, type, new HashSet<ISymbol>(SymbolEqualityComparer.Default));
        if (path is not null) context.Report(MajalDiagnostics.DependencyCycle, type, type.Name, string.Join(", ", path.Select(m => $"'{m.Name}'")));
    }

    /// <summary>The modules from <paramref name="from"/> on that lead to <paramref name="to"/>.</summary>
    private static ImmutableList<INamedTypeSymbol>? PathTo(INamedTypeSymbol to, INamedTypeSymbol from, HashSet<ISymbol> seen)
    {
        foreach (var next in Modules.DependenciesOf(from))
        {
            if (SymbolEqualityComparer.Default.Equals(next, to)) return [next];
            if (seen.Add(next) && PathTo(to, next, seen) is { } rest) return rest.Insert(0, next);
        }

        return null;
    }

    private static void CheckName(SyntaxNodeAnalysisContext context, Modules modules)
    {
        if (context.ContainingSymbol is not { } user || modules.OwnerOf(user is INamedTypeSymbol own ? own : user.ContainingType) is not { } module) return;
        var name = (SimpleNameSyntax)context.Node;
        if (name.FirstAncestorOrSelf<UsingDirectiveSyntax>() is not null || name.IsVar) return;
        if (UsedType(context, name) is not { } used || used.HasMajalAttribute("ModuleAttribute")) return;
        if (modules.OwnerOf(used) is not { } other || SymbolEqualityComparer.Default.Equals(other, module)) return;
        // Order in Order.Open says it already.
        var left = name.Parent switch
        {
            MemberAccessExpressionSyntax access when access.Name == name => access.Expression,
            QualifiedNameSyntax qualified when qualified.Right == name => qualified.Left,
            _ => (ExpressionSyntax?)null,
        };
        if (left is not null && context.SemanticModel.GetSymbolInfo(left, context.CancellationToken).Symbol is INamedTypeSymbol) return;

        var type = used.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat);
        if (!IsExposed(used))
            context.ReportDiagnostic(Diagnostic.Create(MajalDiagnostics.NotExposed, name.GetLocation(), type, module.Name, other.Name));
        else if (!Modules.DependenciesOf(module).Contains(other, SymbolEqualityComparer.Default))
            context.ReportDiagnostic(Diagnostic.Create(MajalDiagnostics.UndeclaredDependency, name.GetLocation(), module.Name, type, other.Name));
    }

    /// <summary>The type that a name uses: the one it names, or the one whose member it names.</summary>
    private static INamedTypeSymbol? UsedType(SyntaxNodeAnalysisContext context, SimpleNameSyntax name) =>
        context.SemanticModel.GetSymbolInfo(name, context.CancellationToken).Symbol switch
        {
            INamedTypeSymbol type => type.OriginalDefinition,
            IMethodSymbol { MethodKind: MethodKind.LocalFunction } => null,
            IMethodSymbol or IPropertySymbol or IFieldSymbol or IEventSymbol => context.SemanticModel.GetSymbolInfo(name, context.CancellationToken).Symbol!.ContainingType?.OriginalDefinition,
            _ => null,
        };

    /// <summary>The modules of this assembly and of those it references.</summary>
    private sealed class Modules(IReadOnlyList<INamedTypeSymbol> all)
    {
        private readonly Dictionary<string, INamedTypeSymbol> _byNamespace = all.GroupBy(Source.NamespaceOf).ToDictionary(g => g.Key, g => g.First());

        public IReadOnlyList<INamedTypeSymbol> All { get; } = all;

        public static Modules Of(Compilation compilation) => new([.. compilation.SourceModule.ReferencedAssemblySymbols
            .Where(a => Source.UsesMajal(a, compilation)).Prepend(compilation.Assembly)
            .SelectMany(a => Source.AllTypes(a.GlobalNamespace)).Where(t => t.HasMajalAttribute("ModuleAttribute"))]);

        public INamedTypeSymbol? OwnerOf(INamedTypeSymbol? type) => type is null ? null
            : ModuleNamespaces.OwnerOf(Source.NamespaceOf(type), _byNamespace.Keys) is { } ns ? _byNamespace[ns] : null;

        public static IEnumerable<INamedTypeSymbol> DependenciesOf(INamedTypeSymbol module) => module.GetAttributes()
            .Where(a => Signatures.IsMajal(a.AttributeClass, "DependsOnAttribute")).Select(a => a.AttributeClass!.TypeArguments[0]).OfType<INamedTypeSymbol>();
    }
}
