namespace Majal;

/// <summary>
/// Marks a value with one entry per supported locale, stored inline on its entity: the generated
/// <c>LocalizedText</c>, <c>OptionalLocalizedText</c> and <c>Localized&lt;T&gt;</c>. With Majal's EF Core
/// integration, a property of such a type is mapped as a JSON column named after the property, unless it is
/// configured explicitly.
/// </summary>
public interface ILocalizedValue;
