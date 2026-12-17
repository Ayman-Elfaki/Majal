using Majal.Common.Abstractions;
using Majal.Generators.Dtos.Model;

namespace Majal.Generators.Dtos.Binding;

/// <summary>Where a DTO type is declared: a namespace and the types it is nested in.</summary>
internal sealed record Placement(string? Namespace, EquatableList<ContainingTypeShape> Containers, string Hint)
{
    /// <summary>Identifies the scope two nested DTOs must not share a name in.</summary>
    public string Id => $"{Namespace}|{string.Join(".", Containers.Select(c => c.NameWithTypeParameters))}";

    /// <summary>How to refer to a type named <paramref name="name"/> declared here, from anywhere.</summary>
    public string ReferenceTo(string name)
    {
        var parts = new List<string>();
        if (Namespace is not null) parts.Add(Namespace);
        parts.AddRange(Containers.Select(c => c.NameWithTypeParameters));
        parts.Add(name);
        return "global::" + string.Join(".", parts);
    }

    public string HintFor(string name) => Hint.Length == 0 ? name : $"{Hint}.{name}";

    /// <summary>Next to <paramref name="shape"/>: its namespace and containing types.</summary>
    public static Placement Beside(TypeShape shape)
    {
        var lastDot = shape.HintName.LastIndexOf('.');
        return new Placement(shape.Namespace, shape.ContainingTypes,
            lastDot < 0 ? "" : shape.HintName.Substring(0, lastDot));
    }

    /// <summary>Inside <paramref name="shape"/>.</summary>
    public static Placement Inside(TypeShape shape) =>
        new(shape.Namespace,
            new EquatableList<ContainingTypeShape>(shape.ContainingTypes.Append(
                new ContainingTypeShape(shape.Keyword, shape.NameWithTypeParameters))),
            shape.HintName);
}

/// <summary>The rules a DTO is built with. Everything but <see cref="Own"/> carries over to nested DTOs.</summary>
/// <param name="Ignored">Names left out of this DTO; dotted entries (<c>Address.City</c>) are passed to nested DTOs.</param>
/// <param name="Own">The declaration whose own configuration applies: set for a declared DTO and its derived DTOs.</param>
internal sealed record Scope(
    DtoSettings Settings,
    EquatableList<FlattenRule> Flatten,
    EquatableList<string> IgnoredTypes,
    EquatableList<string> Ignored,
    DtoDeclaration? Own)
{
    /// <summary>What makes two generated nested DTOs of the same type identical.</summary>
    public string Signature =>
        string.Join("|",
            Settings.FactoryName, Settings.Prefix, Settings.Suffix, Settings.NameMatching,
            string.Join(",", Flatten.Select(f => $"{f.TypeName}:{f.IsReversed}")),
            string.Join(",", IgnoredTypes),
            string.Join(",", Ignored.OrderBy(i => i, StringComparer.OrdinalIgnoreCase)));
}

internal enum DtoRole
{
    /// <summary>A <c>[DtoFor]</c> declaration.</summary>
    Declared,

    /// <summary>A nested DTO nobody declared, generated next to the DTO that needs it.</summary>
    Implicit,

    /// <summary>One DTO per derived type, nested in a polymorphic DTO.</summary>
    Derived
}

internal enum MapKind
{
    /// <summary>The member as is (a collection is copied with <c>ToList</c>).</summary>
    Direct,

    /// <summary>A member of the member: a value object's value or an entity's id.</summary>
    Member,

    /// <summary>A nested DTO.</summary>
    Nested,

    /// <summary><c>Converter.Convert(member)</c>.</summary>
    Convert,

    /// <summary>Nothing to read (reported); <c>default!</c> keeps the rest compiling.</summary>
    Default
}

/// <summary>How <c>FromEntity</c> and <c>Projection</c> read one DTO property from the source.</summary>
internal sealed class ValueMap
{
    public MapKind Kind { get; set; }

    /// <summary>The member path relative to the source; empty for the source itself.</summary>
    public string Access { get; init; } = "";

    /// <summary>The member may be null.</summary>
    public bool IsNullable { get; init; }

    /// <summary>The member is a <c>Nullable&lt;T&gt;</c>, read through <c>.Value</c>.</summary>
    public bool IsNullableValueType { get; init; }

    public bool IsCollection { get; init; }

    /// <summary>Member: the member of the member to read (<c>Value</c>, <c>Id</c>).</summary>
    public string? Accessor { get; init; }

    public DtoNode? Dto { get; init; }

    public string? Converter { get; init; }

    /// <summary>The DTO property's element type, for the cast in a null check (<c>(int?)</c>).</summary>
    public string? ResultType { get; init; }

    /// <summary>Member paths that may be null and must be checked first (nullable flattened VO or MapFrom intermediates).</summary>
    public EquatableList<string>? Guards { get; set; }

    public static ValueMap Default => new() { Kind = MapKind.Default };
}

/// <summary>One DTO property.</summary>
internal sealed class PropertyMap(string name, string type, bool isNullable, string? doc, int? maxLength = null)
{
    public string Name { get; } = name;
    public string Type { get; } = type;
    public bool IsNullable { get; } = isNullable;
    public string? Doc { get; } = doc;

    /// <summary>Emitted as <c>[StringLength]</c>: the length the source type declares for a string member.</summary>
    public int? MaxLength { get; } = maxLength;

    /// <summary>False when the user declared the property, or a polymorphic base declares it.</summary>
    public bool Emit { get; set; } = true;

    /// <summary>Null when <c>FromEntity</c> doesn't set it.</summary>
    public ValueMap? Forward { get; set; }
}

internal enum ArgKind
{
    /// <summary>An expression over the DTO's properties.</summary>
    Expression,

    /// <summary>A nested DTO's own <c>ToEntity</c>.</summary>
    Nested,

    /// <summary>The DTO can't supply it: a parameter of <c>ToEntity</c>.</summary>
    Parameter
}

/// <summary>One argument of the factory call in <c>ToEntity</c>.</summary>
internal sealed class ReverseArg(ParamPlan parameter, ArgKind kind)
{
    public ParamPlan Parameter { get; } = parameter;
    public ArgKind Kind { get; } = kind;
    public string? Expression { get; init; }
    public DtoNode? Child { get; init; }
    public string? Property { get; init; }
    public bool IsNullable { get; init; }
}

/// <summary>One DTO to generate, declared or not.</summary>
internal sealed class DtoNode(DtoRole role, string name, SourcePlan source, Scope scope, DtoDeclaration owner)
{
    public DtoRole Role { get; } = role;
    public string Name { get; } = name;
    public SourcePlan Source { get; } = source;
    public Scope Scope { get; } = scope;

    /// <summary>The declaration this DTO belongs to, or that first needed it; diagnostics are reported there.</summary>
    public DtoDeclaration Owner { get; } = owner;

    /// <summary>How the DTO names itself in its own body (<c>UserDto&lt;TId&gt;</c>).</summary>
    public string Self { get; init; } = name;

    /// <summary>How other code refers to the DTO, fully qualified.</summary>
    public string Reference { get; init; } = name;

    public string Keyword { get; init; } = "record";
    public string Accessibility { get; set; } = "public";

    /// <summary>Declared and implicit DTOs: where the type is declared.</summary>
    public Placement? Placement { get; init; }

    /// <summary>Where the DTOs this one needs are generated.</summary>
    public Placement ChildPlacement { get; init; } = null!;

    public string? Signature { get; init; }
    public DtoNode? Base { get; init; }
    public MapDirection Directions { get; set; }

    public List<DtoNode> DerivedDtos { get; } = [];
    public List<PropertyMap> Properties { get; } = [];
    public List<ReverseArg> Arguments { get; } = [];
    public List<DiagnosticInfo> Diagnostics { get; } = [];

    /// <summary>Includes not found on this DTO's source.</summary>
    public List<string> MissingIncludes { get; } = [];

    public bool IsBuilt { get; set; }
    public bool Failed { get; set; }

    public bool IsPolymorphic => DerivedDtos.Count > 0;
    public bool Forward => Directions.HasFlag(MapDirection.ToDto) && !Failed;
    /// <summary>Whether the DTO carries <c>ExpectedVersion</c> and implements <c>IExpectedVersion</c>.</summary>
    public bool ExpectsVersion { get; set; }

    public bool HasLocale => Source.LocaleType is not null && !IsPolymorphic;

    public string FromName => Source.Kind == SourceKind.ValueObject ? "FromValueObject" : "FromEntity";
    public string ToName => Source.Kind == SourceKind.ValueObject ? "ToValueObject" : "ToEntity";

    public void Reset()
    {
        DerivedDtos.Clear();
        Properties.Clear();
        Arguments.Clear();
        Diagnostics.Clear();
        MissingIncludes.Clear();
        ExpectsVersion = false;
        Failed = false;
    }
}
