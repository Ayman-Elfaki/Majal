using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majal.Common.Abstractions;

public enum ValueKind
{
    /// <summary>Stored and read as it is: numbers, texts, dates, enums.</summary>
    Scalar,

    /// <summary>An <c>[Id]</c> or <c>[ValueObject&lt;T&gt;]</c>, stored and read as its value.</summary>
    ValueObject,

    /// <summary>A positional record made of other values.</summary>
    Composite,

    ValueList,
    NonEmptyList,
}

/// <summary>
/// What generators know about the type of a property or parameter, read from the user's source only: the generated half of
/// a type is not visible to a generator.
/// </summary>
/// <param name="Name">The full name, without a nullable mark at the end.</param>
/// <param name="Primitive">The value inside a value object.</param>
/// <param name="Element">The item of a list.</param>
/// <param name="Members">The parts of a composite.</param>
public sealed record TypeFacts(
    string Name, bool IsValueType, bool IsNullable, ValueKind Kind, string? Primitive, TypeFacts? Element, EquatableList<MemberFacts> Members)
{
    public string NullableName => IsNullable ? Name + "?" : Name;

    public bool IsList => Kind is ValueKind.ValueList or ValueKind.NonEmptyList;

    /// <summary>This type and every type inside it.</summary>
    public IEnumerable<TypeFacts> Flatten()
    {
        yield return this;
        foreach (var inner in (Element is null ? [] : Element.Flatten()).Concat(Members.SelectMany(m => m.Type.Flatten()))) yield return inner;
    }

    public static TypeFacts Of(ITypeSymbol type) => Of(type, []);

    private static TypeFacts Of(ITypeSymbol type, List<ITypeSymbol> path)
    {
        var isNullable = type.NullableAnnotation == NullableAnnotation.Annotated;
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
        {
            type = nullable.TypeArguments[0];
            isNullable = true;
        }

        type = type.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
        var name = type.ToFullyQualifiedName();
        TypeFacts Facts(ValueKind kind, string? primitive = null, TypeFacts? element = null, IEnumerable<MemberFacts>? members = null) =>
            new(name, type.IsValueType, isNullable, kind, primitive, element, new EquatableList<MemberFacts>(members ?? []));

        if (type is not INamedTypeSymbol named) return Facts(ValueKind.Scalar);
        if (PrimitiveOf(named) is { } inner) return Facts(ValueKind.ValueObject, inner);
        if (named.ContainingNamespace?.ToDisplayString() == nameof(Majal) && named.TypeArguments.Length == 1)
        {
            if (named.Name == "ValueList") return Facts(ValueKind.ValueList, element: Of(named.TypeArguments[0], path));
            if (named.Name == "NonEmptyList") return Facts(ValueKind.NonEmptyList, element: Of(named.TypeArguments[0], path));
        }

        if (!named.IsRecord || path.Contains(named, SymbolEqualityComparer.Default)) return Facts(ValueKind.Scalar);
        return Facts(ValueKind.Composite, members: MembersOf(named, [.. path, named]));
    }

    public static IEnumerable<MemberFacts> MembersOf(INamedTypeSymbol record) => MembersOf(record, [record]);

    private static IEnumerable<MemberFacts> MembersOf(INamedTypeSymbol record, List<ITypeSymbol> path) =>
        PrimaryConstructor(record)?.Parameters.Select(p => new MemberFacts(p.Name, Of(p.Type, path), DefaultOf(p))) ?? [];

    /// <summary>The constructor of a positional record: the one whose parameters are all properties.</summary>
    public static IMethodSymbol? PrimaryConstructor(INamedTypeSymbol record) => record.InstanceConstructors
        .Where(c => c.Parameters.Length > 0 && c.DeclaredAccessibility == Accessibility.Public
                    && c.Parameters.All(p => record.GetMembers(p.Name).OfType<IPropertySymbol>().Any()))
        .OrderByDescending(c => c.Parameters.Length)
        .FirstOrDefault();

    private static string? DefaultOf(IParameterSymbol parameter) =>
        parameter.HasExplicitDefaultValue
        && parameter.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is ParameterSyntax { Default.Value: var value }
            ? value.ToString()
            : null;

    /// <summary>The value inside an <c>[Id]</c> or <c>[ValueObject&lt;T&gt;]</c> type.</summary>
    public static string? PrimitiveOf(INamedTypeSymbol type)
    {
        foreach (var attribute in type.GetAttributes())
        {
            if (attribute.AttributeClass is not { } kind || kind.ContainingNamespace?.ToDisplayString() != nameof(Majal)) continue;
            if (kind.Name == "IdAttribute") return "global::System.Guid";
            if (kind is { Name: "ValueObjectAttribute", TypeArguments.Length: 1 }) return kind.TypeArguments[0].ToFullyQualifiedName();
        }

        return null;
    }
}

/// <param name="Default">The source of the parameter's default value, when it has one.</param>
public sealed record MemberFacts(string Name, TypeFacts Type, string? Default = null)
{
    public bool IsRequired => !Type.IsNullable && Default is null;
}
