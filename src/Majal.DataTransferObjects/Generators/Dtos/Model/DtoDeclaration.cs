using Majal.Common.Abstractions;

namespace Majal.Generators.Dtos.Model;

/// <summary>The settings that come from <c>[DtoFor]</c> and <c>[DtoConfig]</c>.</summary>
internal sealed record DtoSettings(
    string FactoryName,
    string Prefix,
    string Suffix,
    NameMatchingStrategy NameMatching,
    MapDirection Directions,
    NestedDtoMode NestedDtos,
    bool ExpectedVersion = false,
    bool RequiredStrings = false);

/// <summary><c>[DtoMember]</c> on one DTO property.</summary>
/// <param name="Using">A converter type with a static <c>Convert</c> method.</param>
/// <param name="Dto">The declared DTO to use for a nested member, as its fully qualified name.</param>
internal sealed record MemberOverride(
    string Name,
    string? MapFrom,
    bool Nullable,
    string? Using,
    string? Dto,
    bool AsId);

/// <summary>A <c>MapFrom</c> path resolved against one source type of the DTO's family.</summary>
/// <param name="Access">The path as written in C#, relative to <c>source</c> (<c>Address.City</c>).</param>
/// <param name="Shape">The shape of the path's last member.</param>
/// <param name="Guards">Intermediate nullable segments relative to <c>source</c> that must be null-checked.</param>
internal sealed record ResolvedPath(
    string SourceKey,
    string Property,
    string Access,
    ValueShape Shape,
    EquatableList<string>? Guards = null);

/// <summary><c>[DtoFlatten&lt;T&gt;]</c>.</summary>
internal sealed record FlattenRule(string TypeName, bool IsReversed);

/// <summary>A property the user declared on the DTO, bound in <c>FromEntity</c> and <c>Projection</c> when a member matches.</summary>
internal sealed record DeclaredProperty(string Name, ValueShape Shape);

/// <summary>
/// Everything one <c>[DtoFor]</c> declaration asks for, read from its symbol: where it lives, its settings and its own
/// configuration. Configuration on a DTO applies to that DTO and its derived DTOs, never to nested DTOs, except the
/// type rules (<see cref="Flatten"/>, <see cref="IgnoredTypes"/>) and dotted ignores (<c>Address.City</c>).
/// </summary>
/// <param name="Accessibility">The declared accessibility keyword, for nested DTOs generated next to it.</param>
/// <param name="Ignored">Names in <c>[DtoIgnore]</c>, including dotted paths.</param>
/// <param name="Includes">Names in <c>[DtoInclude]</c>.</param>
/// <param name="Paths">MapFrom paths resolved against each source type of the family.</param>
internal sealed record DtoDeclaration(
    TypeShape Shape,
    LocationInfo? Location,
    string Accessibility,
    string SourceKey,
    DtoSettings Settings,
    EquatableList<string> Ignored,
    EquatableList<MemberOverride> Overrides,
    EquatableList<FlattenRule> Flatten,
    EquatableList<string> IgnoredTypes,
    EquatableList<string> Includes,
    EquatableList<DeclaredProperty> DeclaredProperties,
    EquatableList<ResolvedPath> Paths,
    string? Summary);

/// <summary>What the extract step produces for one declaration: the declaration and every source plan it reaches.</summary>
internal sealed record DtoUnit(
    DtoDeclaration? Declaration,
    EquatableList<SourcePlan> Plans,
    EquatableList<DiagnosticInfo> Diagnostics);
