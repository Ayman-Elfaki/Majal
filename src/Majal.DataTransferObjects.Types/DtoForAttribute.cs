using System;

namespace Majal;

/// <summary>
/// Marks a class or record as a DTO for the specified type.
/// The DTO properties will be generated based on the target type's specified factory method parameters.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
public sealed class DtoForAttribute<T> : Attribute
{
    /// <summary>
    /// Gets or sets the name of the static factory method used to derive DTO properties.
    /// Defaults to "Create".
    /// </summary>
    public string FactoryMethod { get; set; } = "Create";

    /// <summary>
    /// The generated DTO suffix. Defaults to "Dto".
    /// </summary>
    public string Suffix { get; set; } = "Dto";

    /// <summary>
    /// The generated DTO prefix.
    /// </summary>
    public string? Prefix { get; set; }

    /// <summary>
    /// Name matching strategy for mapping between domain entity members and DTO properties.
    /// Defaults to <see cref="NameMatchingStrategy.Exact"/>.
    /// </summary>
    public NameMatchingStrategy NameMatching { get; set; } = NameMatchingStrategy.Exact;

    /// <summary>
    /// Controls which mapping methods are generated (ToDto, To, or TwoWay).
    /// Defaults to <see cref="MapDirection.TwoWay"/>.
    /// </summary>
    public MapDirection Directions { get; set; } = MapDirection.TwoWay;

    /// <summary>
    /// Whether the DTO of an aggregate carries <c>uint? ExpectedVersion</c>: <c>FromEntity</c> and <c>Projection</c> fill it
    /// with the aggregate's <c>Version</c>, the caller sends it back with an edit, and
    /// <c>db.AssertVersion(aggregate, dto)</c> makes the save fail when someone else saved in between. Defaults to
    /// <see langword="false"/>.
    /// </summary>
    public bool ExpectedVersion { get; set; }

    /// <summary>
    /// Whether non-nullable <c>string</c> members get <c>[Required]</c>, so model validation rejects a blank value (empty
    /// or white space) before it reaches the domain, and the OpenAPI schema marks the member required. Applies to the
    /// DTO and the DTOs generated under it. Defaults to <see langword="false"/>, because a factory may accept an empty
    /// string.
    /// </summary>
    public bool RequiredStrings { get; set; }


    /// <summary>
    /// Where nested DTOs that nobody declared are generated for this DTO. Defaults to the assembly's
    /// <see cref="DtoConfigAttribute.NestedDtos"/>, which defaults to <see cref="NestedDtoMode.Shared"/>.
    /// </summary>
    public NestedDtoMode NestedDtos { get; set; } = NestedDtoMode.Shared;
}