using Majal.Common.Abstractions;

namespace Majal.Generators.Dtos.Model;

/// <summary>What a value is, as far as a DTO is concerned.</summary>
internal enum ShapeKind
{
    /// <summary>Carried as is: primitives, enums, parsable types, dictionaries, type parameters.</summary>
    Scalar,

    /// <summary>A single-value value object, carried as its value (<c>Email</c> as <c>string</c>).</summary>
    Wrapped,

    /// <summary>An entity or a composite value object, carried as a nested DTO.</summary>
    Nested,

    /// <summary>An aggregate, carried as its id.</summary>
    Reference,

    /// <summary>Nothing a DTO can carry (MJ102).</summary>
    Unsupported
}

/// <summary>How a collection is typed in the domain, which decides the conversion back (<c>ToList</c>, <c>ToArray</c>).</summary>
internal enum CollectionKind
{
    None,
    Enumerable,
    ReadOnlyList,
    Array,
    List,
    Set
}

/// <summary>
/// A parameter's or member's type, classified once. For collections the shape describes the element and
/// <see cref="Collection"/> says how the collection is typed.
/// </summary>
/// <param name="TypeName">The element type, fully qualified, without a nullable marker.</param>
/// <param name="IsNullable">The value (or the collection itself) may be null.</param>
/// <param name="IsValueType">The element type is a value type.</param>
/// <param name="Underlying">Wrapped: the carried value's type. Nested entity or Reference: the id type.</param>
/// <param name="Accessor">Wrapped: the member that holds the value (<c>Value</c>).</param>
/// <param name="Target">Nested: the key of the <see cref="SourcePlan"/> to map it with.</param>
/// <param name="UnderlyingIsValueType">Whether <see cref="Underlying"/> is a value type.</param>
internal sealed record ValueShape(
    ShapeKind Kind,
    string TypeName,
    bool IsNullable,
    bool IsValueType,
    CollectionKind Collection,
    string? Underlying = null,
    string? Accessor = null,
    string? Target = null,
    bool UnderlyingIsValueType = false,
    string? Factory = null)
{
    public bool IsCollection => Collection != CollectionKind.None;
}

/// <summary>One parameter of a source type's factory method.</summary>
/// <param name="Name">The parameter name as written, without <c>@</c>.</param>
/// <param name="ParameterType">The parameter's full type, for a <c>ToEntity</c> parameter that takes it as is.</param>
/// <param name="MaxLength">For a string parameter, the length the source type declares for the member of the same name.</param>
internal sealed record ParamPlan(string Name, string ParameterType, ValueShape Shape, string? Doc, int? MaxLength = null);

/// <summary>A readable member of a source type, including members other Majal generators add (<c>Id</c>, <c>CreatedAt</c>).</summary>
internal sealed record SourceMember(string Name, ValueShape Shape, int? MaxLength = null);

internal enum SourceKind
{
    Entity,
    ValueObject,
    Other
}

/// <summary>
/// How one domain type maps, independent of any DTO: its factory parameters, its readable members and, for an abstract
/// type without a factory, the derived types that have one. Computed once per type and factory method name.
/// </summary>
/// <param name="Key">The type and factory method name; see <see cref="KeyOf"/>.</param>
/// <param name="Name">The simple name, used to name nested DTOs.</param>
/// <param name="Derived">Keys of the derived types' plans, for a polymorphic DTO.</param>
/// <param name="LocaleType">For a translatable type, the locale type its DTO carries.</param>
/// <param name="IdType">For an entity, its id type (for <c>AsId</c>).</param>
/// <param name="Summary">The factory method's (or the type's) summary, as <c>///</c> lines.</param>
/// <param name="Ignored">Members marked <c>[DtoIgnore]</c> on the type: no DTO of it carries them.</param>
internal sealed record SourcePlan(
    string Key,
    string TypeName,
    string Name,
    SourceKind Kind,
    bool IsAbstract,
    bool IsValueType,
    string FactoryName,
    bool HasFactory,
    EquatableList<ParamPlan> Parameters,
    EquatableList<SourceMember> Members,
    EquatableList<string> Derived,
    string? LocaleType,
    string? IdType,
    string? Summary,
    EquatableList<string> Ignored)
{
    public static string KeyOf(string typeName, string factoryName) => $"{typeName}|{factoryName}";

    public bool IsPolymorphic => !HasFactory && Derived.Count > 0;
}
