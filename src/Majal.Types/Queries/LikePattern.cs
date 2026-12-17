using System;

namespace Majal;

/// <summary>
/// Builds <c>LIKE</c> patterns from user input with the wildcards escaped, so a search for <c>50%</c> or <c>a_b</c>
/// matches those characters literally. Pass <see cref="Escape"/> as the escape character, for example
/// <c>EF.Functions.Like(p.Name, LikePattern.Contains(term), LikePattern.Escape)</c>.
/// </summary>
public static class LikePattern
{
    /// <summary>The escape character the patterns use.</summary>
    public const string Escape = "\\";

    /// <summary>A pattern matching values that contain <paramref name="term"/> (trimmed).</summary>
    public static string Contains(string term) => "%" + EscapeWildcards(term) + "%";

    /// <summary>A pattern matching values that start with <paramref name="term"/> (trimmed).</summary>
    public static string StartsWith(string term) => EscapeWildcards(term) + "%";

    /// <summary>A pattern matching values that end with <paramref name="term"/> (trimmed).</summary>
    public static string EndsWith(string term) => "%" + EscapeWildcards(term);

    /// <summary><paramref name="term"/> trimmed, with <c>\</c>, <c>%</c> and <c>_</c> escaped.</summary>
    public static string EscapeWildcards(string term)
    {
        if (term is null) throw new ArgumentNullException(nameof(term));

        return term.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
    }
}
