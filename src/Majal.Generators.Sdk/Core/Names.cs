using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Majal.Generators.Sdk;

public static class Names
{
    public static string Camel(string name) => char.ToLowerInvariant(name[0]) + name.Substring(1);

    /// <summary>A parameter or variable name, escaped when it is a keyword.</summary>
    public static string Variable(string name)
    {
        var camel = Camel(name);
        return SyntaxFacts.GetKeywordKind(camel) != SyntaxKind.None || SyntaxFacts.GetContextualKeywordKind(camel) != SyntaxKind.None
            ? "@" + camel
            : camel;
    }

    /// <summary>A property's name in code, escaped when it is a keyword.</summary>
    public static string Member(string name) => SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? "@" + name : name;

    /// <summary><c>SalesOrder</c> as <c>sales_order</c>.</summary>
    public static string Snake(string name)
    {
        var result = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]) && i > 0 && (!char.IsUpper(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1]))))
                result.Append('_');
            result.Append(char.ToLowerInvariant(name[i]));
        }

        return result.ToString();
    }

    public static string Literal(string text) => SymbolDisplay.FormatLiteral(text, quote: true);

    public static AttributeData? MajalAttribute(this ISymbol symbol, string name) => symbol.GetAttributes()
        .FirstOrDefault(a => a.AttributeClass?.Name == name && a.AttributeClass.ContainingNamespace.ToDisplayString() == nameof(Majal));

    /// <summary>The types in <c>[Name&lt;T1, T2&gt;]</c>, each with the attribute it is in. One attribute can name several, so nobody should look at the first only.</summary>
    public static IEnumerable<(AttributeData Attribute, INamedTypeSymbol Type)> TypesInMajal(this ISymbol symbol, string name) => symbol.GetAttributes()
        .Where(a => Signatures.IsMajal(a.AttributeClass, name)).SelectMany(a => a.AttributeClass!.TypeArguments.OfType<INamedTypeSymbol>().Select(t => (a, t)));

    public static bool HasMajalAttribute(this ISymbol symbol, string name) => symbol.MajalAttribute(name) is not null;
}
