using System;

namespace Majal;

/// <summary>
/// Marks a class or record as a database-backed, strongly-typed settings section exposed via <c>ISettings&lt;T&gt;</c>.
/// Majal generates its metadata, default factory, validation wiring, and DI registration with zero runtime reflection.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SettingsAttribute : Attribute
{
    /// <summary>Initializes a new settings attribute whose key defaults to the snake_case type name without a trailing <c>Settings</c> suffix.</summary>
    public SettingsAttribute()
    {
    }

    /// <summary>Initializes a new settings attribute with an explicit section key.</summary>
    /// <param name="key">Stable lowercase key identifying this section within its module.</param>
    public SettingsAttribute(string key)
    {
        Key = key;
    }

    /// <summary>Gets the explicit section key, or <see langword="null"/> to infer it from the type name.</summary>
    public string? Key { get; }

    /// <summary>
    /// Gets or sets the owning module name. Defaults to the enclosing <c>[Module]</c> name when declared inside a
    /// module namespace, or <c>"default"</c> otherwise.
    /// </summary>
    public string? Module { get; set; }

    /// <summary>
    /// Gets or sets whether this settings section supports per-scope overrides (<c>scope ?? global ?? default</c>).
    /// Defaults to <see langword="false"/>.
    /// </summary>
    public bool Scoped { get; set; }
}
