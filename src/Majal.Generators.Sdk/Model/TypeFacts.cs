using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majal.Generators.Sdk;

internal enum ValueKind
{
    /// <summary>Stored and read as it is: numbers, texts, dates, enums.</summary>
    Scalar,

    /// <summary>An <c>[Id]</c> or <c>[ValueObject&lt;T&gt;]</c>, stored and read as its value.</summary>
    ValueObject,

    /// <summary>A positional record made of other values.</summary>
    Composite,

    ValueList,
    NonEmptyList,

    /// <summary>Entities in a table of their own.</summary>
    EntityList,

    /// <summary>Entities that are only ever added.</summary>
    AppendOnly,
}

/// <summary>
/// What generators know about the type of a property or parameter, read from the user's source only: the generated half of
/// a type is not visible to a generator.
/// </summary>
/// <param name="Name">The full name, without a nullable mark at the end.</param>
/// <param name="Primitive">The value inside a value object.</param>
/// <param name="Element">The item of a list.</param>
/// <param name="Members">The parts of a composite.</param>
internal sealed record TypeFacts(
    string Name, bool IsValueType, bool IsNullable, ValueKind Kind, string? Primitive, TypeFacts? Element, EquatableList<MemberFacts> Members)
{
    public string NullableName => IsNullable ? Name + "?" : Name;

    public bool IsList => Kind is ValueKind.ValueList or ValueKind.NonEmptyList;

    public bool HoldsEntities => Kind is ValueKind.EntityList or ValueKind.AppendOnly;

    /// <summary>Whether it is a record with records or lists inside, or a list of those: too deep for columns, so stored as JSON.</summary>
    public bool IsDeep => Kind == ValueKind.Composite ? Members.Any(m => m.Type.Kind is not (ValueKind.Scalar or ValueKind.ValueObject)) : IsList && Element!.IsDeep;

    /// <summary>The id of an entity.</summary>
    public TypeFacts? Id => Members.FirstOrDefault(m => m.Name == "Id")?.Type;

    /// <summary>The row generated for an entity.</summary>
    public string RowName => Name + "Row";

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
            if (named.Name == "EntityList") return Facts(ValueKind.EntityList, element: Of(named.TypeArguments[0], path));
            if (named.Name == "AppendOnly") return Facts(ValueKind.AppendOnly, element: Of(named.TypeArguments[0], path));
        }

        if (!named.IsRecord || path.Contains(named, SymbolEqualityComparer.Default)) return Facts(ValueKind.Scalar);
        return Facts(ValueKind.Composite, members: MembersOf(named, [.. path, named]));
    }

    /// <summary>The data of a record, its base types' included.</summary>
    public static IEnumerable<IPropertySymbol> StoredOf(INamedTypeSymbol record)
    {
        for (var type = record; type is { SpecialType: not SpecialType.System_Object }; type = type.BaseType)
        {
            foreach (var property in type.GetMembers().OfType<IPropertySymbol>().Where(AggregateModel.IsStored)) yield return property;
        }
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

    private static string? DefaultOf(IParameterSymbol parameter)
    {
        if (!parameter.HasExplicitDefaultValue) return null;
        if (parameter.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is ParameterSyntax { Default.Value: var value }) return value.ToString();
        // A record from another assembly has no source, only the value.
        return parameter.ExplicitDefaultValue is { } constant
            ? $"({parameter.Type.ToFullyQualifiedName()})({SymbolDisplay.FormatPrimitive(constant, quoteStrings: true, useHexadecimalNumbers: false)}{(constant is decimal ? "m" : "")})"
            : "default";
    }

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
internal sealed record MemberFacts(string Name, TypeFacts Type, string? Default = null)
{
    public bool IsRequired => !Type.IsNullable && Default is null;
}
