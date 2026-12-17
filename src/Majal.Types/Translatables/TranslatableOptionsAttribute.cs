using System;

namespace Majal;

/// <summary>
/// Configures Translatable generator defaults at the assembly level.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false, Inherited = false)]
public sealed class TranslatableOptionsAttribute(params string[] supportedLocales) : Attribute
{
    /// <summary>
    /// The supported locales for the application.
    /// When specified, <c>TranslatableExtensions</c> and <c>LocalizedText</c> are generated.
    /// </summary>
    public string[] SupportedLocales { get; } = supportedLocales;

    /// <summary>
    /// The default locale type for translatables that use the non-generic <c>[Translatable]</c> attribute.
    /// When set, <c>[Translatable]</c> uses this type instead of <see langword="string"/>.
    /// </summary>
    public Type? DefaultLocaleType { get; set; }

    /// <summary>
    /// Optional namespace for the generated <c>TranslatableExtensions</c> and <c>LocalizedText</c>. Defaults to <c>Majal</c>.
    /// </summary>
    public string? Namespace { get; set; }

    /// <summary>
    /// Whether to generate the inline <c>LocalizedText</c>, <c>OptionalLocalizedText</c>, and <c>Localized&lt;T&gt;</c>
    /// records, with one property per supported locale, next to <c>TranslatableExtensions</c>. Defaults to
    /// <see langword="true"/>; turn it off if your project already has types with those names.
    /// </summary>
    public bool GenerateLocalizedText { get; set; } = true;

    /// <summary>
    /// The exception the generated <c>LocalizedText</c> throws for a blank text, such as the application's own domain
    /// exception; it is constructed with a message and the code <c>required</c>, so it needs a <c>(string, string)</c>
    /// constructor. Defaults to <see cref="DomainException"/>.
    /// </summary>
    public Type? RequiredTextException { get; set; }
}
