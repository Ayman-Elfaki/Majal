# Translatables Guide

Building applications for a global audience often requires storing and managing content in multiple languages.

Majal provides the `[Translatable]` attribute to help you consistently identify and handle localized content in your domain model.

## Usage

Mark your class with the `[Translatable]` attribute. The class must be `partial`.

```csharp
using Majal;

namespace MyProject.Domain;

[Entity]
[Translatable]
public partial class ProductDescription
{
    public required string Name { get; init; }
    public required string Description { get; init; }
}

// Usage
var desc = new ProductDescription
{
    Name = "Hammer",
    Locale = "en-US",
    Description = "A tool for driving nails."
};
```

## Generated Code

The `[Translatable]` generator produces a partial class that:

1.  **Implements `ITranslatable<string>`** (or `ITranslatable<TLocale>` when using `[Translatable<TLocale>]`): An interface for translatable entities.
2.  **Adds the `Locale` Property**:
    *   `Locale`: A required `string` property that stores the language and region associated with the content.

### Example of Generated Code Structure

```csharp
partial class ProductDescription : global::Majal.ITranslatable<string>
{
    public required global::System.String Locale { get; set; }
}
```

## Configuring Supported Locales (`[TranslatableOptions]`)

You can configure application-level supported locales using the `[assembly: TranslatableOptions]` attribute in `AssemblyInfo.cs` (or any source file):

```csharp
using Majal;

[assembly: TranslatableOptions("ar", "en")]
// Or with named options:
// [assembly: TranslatableOptions("ar", "en", Namespace = "MyProject.Localization")]
```

### Generated Extension Methods (`TranslatableExtensions`)

When `SupportedLocales` is specified, the generator produces `TranslatableExtensions.g.cs`:

```csharp
public static class TranslatableExtensions
{
    public static readonly string[] Locales = ["ar", "en"];

    public static void ThrowIfMissingTranslations(this IEnumerable<ITranslatable<string>> translations);
    public static bool IsMissingTranslations(this IEnumerable<ITranslatable<string>> translations);
    public static bool IsLocaleSupported(this string locale);
}
```

#### Usage Example

```csharp
// Check if a locale is supported
if (!locale.IsLocaleSupported())
{
    throw new ArgumentException($"Locale {locale} is not supported.");
}

// Ensure all required language translations are provided
var descriptions = new List<ProductDescription> { /* ... */ };
descriptions.ThrowIfMissingTranslations(); // Throws DomainException (code "missing_translations") if any configured locale is missing
```

## Inline localized text (`LocalizedText`)

A translation table suits content with many fields or many languages. For a short name or title in a fixed set of
languages, it is simpler to keep every language on the entity itself. When `SupportedLocales` is set, Majal also
generates two records for that, with one property per locale: `LocalizedText` for required text and `Localized<T>`
for anything optional or not text:

```csharp
[assembly: TranslatableOptions("en", "ar")]

[Entity]
public sealed partial class Room
{
    public LocalizedText Name { get; private set; } = null!;          // required in every locale
    public Localized<string?> Story { get; private set; } = Localized<string?>.Empty; // may be empty
}

var name = new LocalizedText(en: "Garden Suite", ar: "جناح الحديقة");
name.En;            // "Garden Suite"
name.In("ar-SA");   // "جناح الحديقة"; matched on the language, unknown locales fall back to the first one
```

- `LocalizedText` trims each value and throws (`DomainException` with code `required`) when one is blank, so
  new values are never empty. Reading a stored value does not re-run the check, so one bad row cannot break a query.
  To throw your own exception instead, name it on the options; it is constructed with the message and the code:
  `[assembly: TranslatableOptions("en", "ar", RequiredTextException = typeof(AppDomainException))]`.
- `Localized<string?>` is optional text: it trims each value, stores blanks as `null`, and `In(...)` falls back to
  another locale that has text. `Localized<string?>.Empty` has none.
- Locale codes become property names: `en` → `En`, `pt-BR` → `PtBr`.

Both are records (value equality). With Majal's EF Core integration they are stored as a JSON column named after the
property without any configuration (see [EF Core](ef-core.md#localized-values-are-json-columns)); configure
`builder.ComplexProperty(r => r.Name)` yourself to keep one column per locale instead. Set `GenerateLocalizedText = false` on
`TranslatableOptions` if your project already has types with these names.

### Other values per locale (`Localized<T>`)

`Localized<T>` holds any value that differs per language, such as optional text (`Localized<string?>`, above) or an image
with lettering in each language:

```csharp
public Localized<Guid?> Logo { get; private set; } = Localized<Guid?>.Empty;

var logo = new Localized<Guid?>(en: englishLogoId, ar: null);
logo.In("ar");     // englishLogoId: a missing locale falls back to the first present one
logo.Values();     // the distinct present values, e.g. to check that every referenced asset exists
```

A locale is missing when it is `null` (or a blank string, which is stored as `null`), so use a nullable `T` when a locale may have no value; a `0`
in a `Localized<int>` is a value. Map it like `LocalizedText`, as a JSON or complex column.

## Benefits

*   **Standardized Localization**: Ensures all translatable entities use the same naming convention for culture information.
*   **Reduced Boilerplate**: Automatically implements the `Locale` property, interface, and validation extensions.
*   **Compile-Time & Runtime Validation**: Validates completeness of translations against configured locales.
*   **Strongly Typed Cultures**: Uses the string type (or configured custom type) for representing locales.
