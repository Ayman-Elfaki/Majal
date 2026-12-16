using Microsoft.CodeAnalysis;

namespace Majal.Common.Abstractions;

/// <summary>
/// The one way generators turn a type symbol into source: fully qualified with <c>global::</c>, C# keywords for special
/// types, and nullable reference annotations kept. Generated code never depends on the user's usings or on namespaces
/// that shadow <c>System</c>.
/// </summary>
public static class TypeNames
{
    public static readonly SymbolDisplayFormat Format = SymbolDisplayFormat.FullyQualifiedFormat
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    public static string ToFullyQualifiedName(this ITypeSymbol type) => type.ToDisplayString(Format);
}

public static class CrefExtensions
{
    /// <summary><c>Box&lt;T&gt;</c> as it must appear in a <c>cref</c>: <c>Box{T}</c>.</summary>
    public static string ToCref(this string name) => name.Replace('<', '{').Replace('>', '}');
}
