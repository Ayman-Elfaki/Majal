using Microsoft.CodeAnalysis;

namespace Majal.Generators.Sdk;

internal sealed record ModuleModel(TypeShape Shape, string Name, EquatableList<string> DependsOn)
{
    public static ModuleModel Extract(INamedTypeSymbol symbol, Diagnostics diagnostics, CancellationToken ct) => new(
        TypeShape.From(symbol),
        symbol.MajalAttribute("ModuleAttribute")!.ConstructorArguments.FirstOrDefault().Value as string ?? Names.Snake(symbol.Name),
        new(symbol.GetAttributes().Where(a => a.AttributeClass is { Name: "DependsOnAttribute", TypeArguments.Length: 1 })
            .Select(a => a.AttributeClass!.TypeArguments[0].ToFullyQualifiedName())));
}

internal static class ModuleNamespaces
{
    /// <summary>The innermost module namespace that <paramref name="ns"/> is in.</summary>
    public static string? OwnerOf(string ns, IEnumerable<string?> modules) => modules
        .Where(m => m is not null && (ns == m || ns.StartsWith(m + ".", StringComparison.Ordinal)))
        .OrderByDescending(m => m!.Length).FirstOrDefault();
}

/// <summary>Something a module contains, as the call that describes it.</summary>
internal sealed record ModuleItem(string Namespace, string Call);
