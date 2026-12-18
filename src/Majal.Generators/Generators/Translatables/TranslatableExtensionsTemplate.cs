using Majal.Common.Abstractions;

namespace Majal.Generators.Translatables;

public sealed class TranslatableExtensionsTemplate : BaseTemplate
{
    public string Namespace { get; init; } = "Majal";
    public string[] Locales { get; init; } = [];
    public string LocaleType { get; init; } = "string";

    public override string TransformText()
    {
        Clear();

        var locales = string.Join(", ", Locales.Select(l => $"\"{l}\""));
        var isStringLocale = LocaleType is "string" or "global::System.String";
        var localeText = isStringLocale ? "t.Locale" : "t.Locale?.ToString()";
        var localeKey = isStringLocale ? "locale" : "locale.ToString()";
        var translations = $"global::System.Collections.Generic.IEnumerable<global::Majal.ITranslatable<{LocaleType}>>";

        WriteFileHeader();
        WriteLines($$"""
            namespace {{Namespace}};

            /// <summary>
            /// Provides extension methods and supported locales for translatable entities.
            /// </summary>
            public static class TranslatableExtensions
            {
                /// <summary>
                /// The supported locales configured for the application.
                /// </summary>
                public static readonly string[] Locales = [{{locales}}];

                /// <summary>
                /// Throws an exception if any supported locale is missing from the translations collection.
                /// </summary>
                public static void ThrowIfMissingTranslations(this {{translations}} translations)
                {
                    if (translations is null)
                    {
                        throw new global::System.ArgumentNullException(nameof(translations));
                    }

                    if (translations.IsMissingTranslations())
                    {
                        throw new global::Majal.DomainException(
                            $"Missing translations, please provide translations for {string.Join(',', Locales)}",
                            "missing_translations");
                    }
                }

                /// <summary>
                /// Checks whether any supported locale is missing from the translations collection.
                /// </summary>
                public static bool IsMissingTranslations(this {{translations}} translations)
                {
                    if (translations is null) return true;
                    return !global::System.Linq.Enumerable.All(Locales, l => global::System.Linq.Enumerable.Any(translations,
                        t => string.Equals({{localeText}}, l, global::System.StringComparison.OrdinalIgnoreCase)));
                }

                /// <summary>
                /// Checks whether the specified locale is supported.
                /// </summary>
                public static bool IsLocaleSupported(this {{LocaleType}} locale) =>
                    locale is not null && global::System.Linq.Enumerable.Contains(Locales, {{localeKey}}, global::System.StringComparer.OrdinalIgnoreCase);
            }
            """);

        return ToString();
    }
}
