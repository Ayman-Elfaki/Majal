using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Generators;

/// <summary>Analyzers see the generated half of a type too; these tell the user's own half apart.</summary>
internal static class Source
{
    public static IEnumerable<TSymbol> Own<TSymbol>(this INamedTypeSymbol type)
        where TSymbol : ISymbol =>
        type.GetMembers().OfType<TSymbol>().Where(m => OwnLocation(m) is not null && !m.IsImplicitlyDeclared);

    public static Location? OwnLocation(ISymbol symbol) =>
        symbol.Locations.FirstOrDefault(l => l.SourceTree is { FilePath: var path } && !path.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase));

    public static void Report(this SymbolAnalysisContext context, DiagnosticDescriptor descriptor, ISymbol symbol, params string[] arguments)
    {
        if (OwnLocation(symbol) is { } location) context.ReportDiagnostic(Diagnostic.Create(descriptor, location, arguments));
    }

    public static string NamespaceOf(INamedTypeSymbol type) => type.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : "";

    /// <summary>The last part of a full name, for messages.</summary>
    public static string ShortName(string fullName) => fullName.Substring(fullName.LastIndexOfAny(['.', ':']) + 1);

    /// <summary>Whether an assembly is part of the application, as far as Majal can tell: this one, or one that uses Majal.</summary>
    public static bool UsesMajal(IAssemblySymbol? assembly, Compilation compilation) => assembly is not null
        && (SymbolEqualityComparer.Default.Equals(assembly, compilation.Assembly)
            || (!assembly.Name.StartsWith("Majal", StringComparison.Ordinal) && assembly.Modules.Any(m => m.ReferencedAssemblies.Any(r => r.Name == "Majal.Abstractions"))));

    public static bool Implements(this ITypeSymbol type, string name) => type.AllInterfaces.Any(i => Common.Abstractions.Signatures.IsMajal(i, name));

    public static IEnumerable<INamedTypeSymbol> AllTypes(INamespaceOrTypeSymbol parent)
    {
        foreach (var member in parent.GetMembers().OfType<INamespaceOrTypeSymbol>())
        {
            if (member is INamedTypeSymbol type) yield return type;
            foreach (var inner in AllTypes(member)) yield return inner;
        }
    }
}
