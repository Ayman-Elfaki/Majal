using System.Text;
using Majal.Common.Abstractions;

namespace Majal.Generators.Translatables;

/// <summary>
/// Emits <c>LocalizedText</c>, <c>OptionalLocalizedText</c> and <c>Localized&lt;T&gt;</c>: inline values with one property per supported
/// locale, for text stored on the entity itself (a JSON or complex column) instead of in a translation table.
/// </summary>
public sealed class LocalizedTextTemplate : BaseTemplate
{
    public string Namespace { get; init; } = "Majal";
    public string[] Locales { get; init; } = [];
    public string? ExceptionType { get; init; }
    public bool ExceptionHasStringConstructor { get; init; } = true;

    public override string TransformText()
    {
        Clear();
        var members = Locales.Select(l => (Locale: l, Property: PropertyName(l), Parameter: ParameterName(l)))
            .ToArray();
        var fallback = members[0];
        var others = members.Skip(1).ToArray();
        var requiredThrow = ExceptionType is not null && ExceptionHasStringConstructor
            ? $"throw new {ExceptionType}($\"The text in '{{locale}}' is required.\");"
            : "throw new global::Majal.DomainException($\"The text in '{locale}' is required.\", \"required\");";

        WriteFileHeader();
        WriteLines($$"""
            namespace {{Namespace}};

            /// <summary>
            /// Text required in every supported locale, stored inline on the entity (map it as a JSON or complex column).
            /// Every locale is mandatory, so readers never fall back to a blank string.
            /// </summary>
            public sealed record LocalizedText : global::Majal.ILocalizedValue
            {
                /// <summary>For EF Core: reading a stored value never re-runs the rules, so one bad row cannot break a query.</summary>
                private LocalizedText()
                {
                    {{Each(members, m => $"{m.Property} = string.Empty;", 2)}}
                }

                /// <summary>Creates the text; every value is trimmed and must not be blank.</summary>
                public LocalizedText({{string.Join(", ", members.Select(m => $"string {m.Parameter}"))}})
                {
                    {{Each(members, m => $"{m.Property} = Required({m.Parameter}, \"{m.Locale}\");", 2)}}
                }

                {{Each(members, m => $"/// <summary>Gets the text in <c>{m.Locale}</c>.</summary>\npublic string {m.Property} {{ get; init; }}\n", 1)}}
                /// <summary>
                /// Gets the text for <paramref name="locale"/> (matched on its language, so <c>{{fallback.Locale}}-XX</c> finds
                /// <c>{{fallback.Locale}}</c>). Unknown or missing locales fall back to <c>{{fallback.Locale}}</c>.
                /// </summary>
                public string In(string? locale) => LocalizedTextLocales.Normalize(locale) switch
                {
                    {{Each(others, m => $"\"{m.Locale}\" => {m.Property},", 2)}}
                    _ => {{fallback.Property}},
                };

                /// <inheritdoc />
                public override string ToString() => {{fallback.Property}};

                private static string Required(string? value, string locale)
                {
                    if (string.IsNullOrWhiteSpace(value))
                        {{requiredThrow}}
                    return value!.Trim();
                }
            }

            /// <summary>
            /// Localized text that may be left empty in any locale. Reading a missing locale falls back to another one.
            /// </summary>
            public sealed record OptionalLocalizedText : global::Majal.ILocalizedValue
            {
                /// <summary>Text that is empty in every locale.</summary>
                public static readonly OptionalLocalizedText Empty = new({{string.Join(", ", members.Select(_ => "null"))}});

                /// <summary>For EF Core: reading a stored value keeps it as stored.</summary>
                private OptionalLocalizedText()
                {
                }

                /// <summary>Creates the text; blank values are stored as <see langword="null"/>.</summary>
                public OptionalLocalizedText({{string.Join(", ", members.Select(m => $"string? {m.Parameter}"))}})
                {
                    {{Each(members, m => $"{m.Property} = string.IsNullOrWhiteSpace({m.Parameter}) ? null : {m.Parameter}!.Trim();", 2)}}
                }

                {{Each(members, m => $"/// <summary>Gets the text in <c>{m.Locale}</c>, if any.</summary>\npublic string? {m.Property} {{ get; init; }}\n", 1)}}
                /// <summary>Gets whether every locale is empty.</summary>
                public bool IsEmpty => {{string.Join(" && ", members.Select(m => $"{m.Property} is null"))}};

                /// <summary>
                /// Gets the text for <paramref name="locale"/>, or the first non-empty locale in the configured order.
                /// </summary>
                public string? In(string? locale) => LocalizedTextLocales.Normalize(locale) switch
                {
                    {{Each(others, m => $"\"{m.Locale}\" => {Coalesce(members, m)},", 2)}}
                    _ => {{Coalesce(members, fallback)}},
                };
            }

            /// <summary>
            /// A value that differs per locale, such as an image with lettering in each language. A locale is missing when
            /// it is <see langword="null"/> (or a blank string), so use a nullable <typeparamref name="T"/> such as
            /// <c>Localized&lt;Guid?&gt;</c> when a locale may have none. Reading a missing locale falls back to another one.
            /// </summary>
            public sealed record Localized<T> : global::Majal.ILocalizedValue
            {
                /// <summary>A value that is missing in every locale.</summary>
                public static readonly Localized<T> Empty = new({{string.Join(", ", members.Select(_ => "default!"))}});

                /// <summary>Creates the value.</summary>
                public Localized({{string.Join(", ", members.Select(m => $"T {m.Parameter}"))}})
                {
                    {{Each(members, m => $"{m.Property} = {m.Parameter};", 2)}}
                }

                {{Each(members, m => $"/// <summary>Gets the value in <c>{m.Locale}</c>.</summary>\npublic T {m.Property} {{ get; init; }}\n", 1)}}
                /// <summary>Gets whether every locale is missing.</summary>
                public bool IsEmpty => {{string.Join(" && ", members.Select(m => $"IsMissing({m.Property})"))}};

                /// <summary>
                /// Gets the value for <paramref name="locale"/>, or the first present locale in the configured order.
                /// </summary>
                public T In(string? locale) => LocalizedTextLocales.Normalize(locale) switch
                {
                    {{Each(others, m => $"\"{m.Locale}\" => {FirstPresent(members, m)},", 2)}}
                    _ => {{FirstPresent(members, fallback)}},
                };

                /// <summary>Gets the present values, in the configured locale order and without duplicates.</summary>
                public global::System.Collections.Generic.IEnumerable<T> Values()
                {
                    var seen = new global::System.Collections.Generic.List<T>();
                    {{Each(members, m => $"if (!IsMissing({m.Property}) && !seen.Contains({m.Property})) seen.Add({m.Property});", 2)}}
                    return seen;
                }

                private static bool IsMissing(T value) => value is null || value is string text && string.IsNullOrWhiteSpace(text);
            }

            internal static class LocalizedTextLocales
            {
                /// <summary>Maps a locale or culture name to the supported locale with the same language.</summary>
                public static string Normalize(string? locale)
                {
                    if (string.IsNullOrWhiteSpace(locale)) return "{{fallback.Locale}}";
                    {{Each(members, m => $"if (string.Equals(locale, \"{m.Locale}\", global::System.StringComparison.OrdinalIgnoreCase)) return \"{m.Locale}\";", 2)}}
                    {{Each(members, m => $"if (locale!.StartsWith(\"{m.Locale}-\", global::System.StringComparison.OrdinalIgnoreCase)) return \"{m.Locale}\";", 2)}}
                    return "{{fallback.Locale}}";
                }
            }
            """);

        return ToString();
    }

    /// <summary>
    /// One rendered line (or block) per item, joined so that every line after the first lands at
    /// <paramref name="levels"/> indents, matching the placeholder's own position in the raw string.
    /// </summary>
    private static string Each<T>(IEnumerable<T> items, Func<T, string> render, int levels)
    {
        var indent = new string(' ', levels * 4);
        var lines = string.Join("\n", items.Select(render)).Split('\n');
        return string.Join("\n", lines.Select((line, i) => i == 0 || line.Length == 0 ? line : indent + line));
    }

    private static string Coalesce((string Locale, string Property, string Parameter)[] members,
        (string Locale, string Property, string Parameter) first)
    {
        var ordered = new[] { first }.Concat(members.Where(m => m.Locale != first.Locale));
        return string.Join(" ?? ", ordered.Select(m => m.Property));
    }

    private static string FirstPresent((string Locale, string Property, string Parameter)[] members,
        (string Locale, string Property, string Parameter) first)
    {
        var ordered = new[] { first }.Concat(members.Where(m => m.Locale != first.Locale)).ToArray();
        var expression = ordered[ordered.Length - 1].Property;
        for (var i = ordered.Length - 2; i >= 0; i--)
            expression = $"!IsMissing({ordered[i].Property}) ? {ordered[i].Property} : {expression}";
        return expression;
    }

    /// <summary><c>en</c> → <c>En</c>, <c>pt-BR</c> → <c>PtBr</c>.</summary>
    internal static string PropertyName(string locale)
    {
        var builder = new StringBuilder();
        foreach (var part in locale.Split(['-', '_'], StringSplitOptions.RemoveEmptyEntries))
        {
            builder.Append(char.ToUpperInvariant(part[0]));
            builder.Append(part.Substring(1).ToLowerInvariant());
        }

        return builder.ToString();
    }

    private static string ParameterName(string locale)
    {
        var name = PropertyName(locale);
        var parameter = char.ToLowerInvariant(name[0]) + name.Substring(1);
        return parameter is "as" or "is" or "in" or "do" ? "@" + parameter : parameter;
    }
}
