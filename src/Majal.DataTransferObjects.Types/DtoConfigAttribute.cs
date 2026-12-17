using System;

namespace Majal;

/// <summary>
/// Sets assembly-level defaults for DTO generation and mapping.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false, Inherited = false)]
public sealed class DtoConfigAttribute : Attribute
{
    /// <summary>
    /// Gets or sets the default name of the static factory method used to derive DTO properties.
    /// Defaults to "Create".
    /// </summary>
    public string FactoryMethod { get; set; } = "Create";

    /// <summary>
    /// The generated DTO suffix. Defaults to "Dto".
    /// </summary>
    public string Suffix { get; set; } = "Dto";

    /// <summary>
    /// The prefix of generated nested DTO names (<c>{Prefix}{Type}{Suffix}</c>). Defaults to none; with
    /// <see cref="NestedDtoMode.PerRoot"/> it defaults to the root DTO's name, as before.
    /// </summary>
    public string? Prefix { get; set; }

    /// <summary>
    /// Default name matching strategy. Defaults to <see cref="NameMatchingStrategy.Exact"/>.
    /// </summary>
    public NameMatchingStrategy NameMatching { get; set; } = NameMatchingStrategy.Exact;

    /// <summary>
    /// Default mapping direction. Defaults to <see cref="MapDirection.TwoWay"/>.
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
    /// Where nested DTOs that nobody declared are generated. Defaults to <see cref="NestedDtoMode.Shared"/>.
    /// </summary>
    public NestedDtoMode NestedDtos { get; set; } = NestedDtoMode.Shared;
}
