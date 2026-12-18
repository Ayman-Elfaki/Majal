using System;

namespace Majal;

/// <summary>
/// Identifies a strongly-typed module settings section stored as JSON in its owning module's <c>settings</c> table.
/// </summary>
/// <param name="key">Stable lowercase key identifying this section within its module.</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SettingSectionAttribute(string key) : Attribute
{
    /// <summary>Gets the stable key identifying this section within its module.</summary>
    public string Key { get; } = key;

    /// <summary>
    /// Gets or sets whether this section allows per-scope overrides (<c>scope ?? global ?? default</c>). Defaults to
    /// <see langword="false"/>.
    /// </summary>
    public bool SupportsScopeOverride { get; set; }
}

/// <summary>
/// Contract implemented by typed settings section documents to validate and normalize their values before persistence.
/// </summary>
/// <typeparam name="TSelf">The concrete settings section type.</typeparam>
public interface ISettingSection<out TSelf>
    where TSelf : class, ISettingSection<TSelf>
{
    /// <summary>Normalizes and validates all fields, throwing <see cref="DomainException"/> on rule violations.</summary>
    TSelf Validated();
}
