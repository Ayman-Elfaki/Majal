using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majal.Common.Abstractions;

/// <summary>A type that encloses the generated type, re-declared as a partial around it.</summary>
public readonly record struct ContainingTypeShape(string Keyword, string NameWithTypeParameters);

/// <summary>
/// Everything needed to open another partial declaration of a type: its namespace, the types it is nested in, its
/// keyword and name, and a hint name that is unique in the compilation. Templates never format these themselves.
/// </summary>
public readonly record struct TypeShape(
    string? Namespace,
    EquatableList<ContainingTypeShape> ContainingTypes,
    string Keyword,
    string Name,
    string NameWithTypeParameters,
    string FullyQualifiedName,
    string HintName,
    bool IsSealed,
    bool IsAbstract,
    bool IsValueType,
    bool IsRecord)
{
    public static TypeShape From(INamedTypeSymbol symbol)
    {
        var containing = new List<ContainingTypeShape>();
        for (var current = symbol.ContainingType; current is not null; current = current.ContainingType)
            containing.Insert(0, new ContainingTypeShape(KeywordOf(current), NameWithTypeParametersOf(current)));

        return new TypeShape(
            symbol.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : null,
            new EquatableList<ContainingTypeShape>(containing),
            KeywordOf(symbol),
            symbol.Name,
            NameWithTypeParametersOf(symbol),
            symbol.ToFullyQualifiedName(),
            HintNameOf(symbol),
            symbol.IsSealed,
            symbol.IsAbstract,
            symbol.IsValueType,
            symbol.IsRecord);
    }

    /// <summary>
    /// A hint name that is unique per type: the namespace, the containing types and the type itself, with generic arity
    /// (<c>Shop.Catalog.Box_1</c>), so types with the same name in different namespaces or nestings don't collide.
    /// </summary>
    public static string HintNameOf(INamedTypeSymbol symbol)
    {
        var parts = new List<string>();
        for (ISymbol? current = symbol; current is INamedTypeSymbol type; current = type.ContainingSymbol)
            parts.Insert(0, type.MetadataName);
        if (symbol.ContainingNamespace is { IsGlobalNamespace: false } ns) parts.Insert(0, ns.ToDisplayString());

        var chars = string.Join(".", parts).Select(c => char.IsLetterOrDigit(c) || c is '.' or '_' ? c : '_');
        return new string(chars.ToArray());
    }

    private static string KeywordOf(INamedTypeSymbol symbol) => symbol switch
    {
        { IsRecord: true, IsValueType: true } => "record struct",
        { IsRecord: true } => "record",
        { TypeKind: TypeKind.Struct } => "struct",
        { TypeKind: TypeKind.Interface } => "interface",
        _ => "class"
    };

    private static string NameWithTypeParametersOf(INamedTypeSymbol symbol) =>
        symbol.TypeParameters.Length == 0
            ? symbol.Name
            : $"{symbol.Name}<{string.Join(", ", symbol.TypeParameters.Select(t => t.Name))}>";
}

/// <summary>Checks that every declaration of a type, and of each type it is nested in, is <c>partial</c>.</summary>
public static class PartialDeclarations
{
    /// <summary>The first type (the target or one of its containers) that has a non-partial declaration.</summary>
    public static INamedTypeSymbol? FindNonPartial(INamedTypeSymbol symbol, CancellationToken ct)
    {
        for (var current = symbol; current is not null; current = current.ContainingType)
        {
            foreach (var reference in current.DeclaringSyntaxReferences)
            {
                if (reference.GetSyntax(ct) is TypeDeclarationSyntax declaration &&
                    !declaration.Modifiers.Any(SyntaxKind.PartialKeyword))
                    return current;
            }
        }

        return null;
    }
}
