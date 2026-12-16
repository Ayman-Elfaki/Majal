using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net.Mail;

namespace Majal;

/// <summary>
/// Invariant checks for domain code. A failed check throws a <see cref="DomainException"/>, so a broken rule surfaces as
/// a 422 with a translatable code rather than as a server error. Validators check request shape; the domain checks
/// rules with these.
/// </summary>
public static class Guard
{
    /// <summary>Throws when <paramref name="condition"/> is true.</summary>
    public static void Against([DoesNotReturnIf(true)] bool condition, string message, string? code = null)
    {
        if (condition) throw new DomainException(message, code);
    }

    /// <summary>The value, trimmed; throws when it is null or blank.</summary>
    public static string NotBlank([NotNull] string? value, string name, string? code = null)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new DomainException($"{name} is required.", code ?? "required");
        return value!.Trim();
    }

    /// <summary>The value, trimmed, or <see langword="null"/> when it is blank.</summary>
    public static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value!.Trim();

    /// <summary>The value, trimmed; throws when it is blank or longer than <paramref name="maxLength"/>.</summary>
    public static string MaxLength([NotNull] string? value, int maxLength, string name, string? code = null)
    {
        var text = NotBlank(value, name, code);
        Against(text.Length > maxLength, $"{name} is at most {maxLength} characters.", code ?? "too_long");
        return text;
    }

    /// <summary>An enum value that is one of the declared members (a cast or deserialized number may not be).</summary>
    public static T Defined<T>(T value, string name, string? code = null)
        where T : struct, Enum
    {
        Against(!Enum.IsDefined(typeof(T), value), $"{name} is not valid.", code ?? "invalid");
        return value;
    }

    /// <summary>Throws when <paramref name="value"/> is negative.</summary>
    public static decimal NotNegative(decimal value, string name, string? code = null)
    {
        Against(value < 0, $"{name} cannot be negative.", code ?? "negative");
        return value;
    }

    /// <summary>Throws when <paramref name="value"/> is negative.</summary>
    public static int NotNegative(int value, string name, string? code = null)
    {
        Against(value < 0, $"{name} cannot be negative.", code ?? "negative");
        return value;
    }

    /// <summary>Throws when <paramref name="value"/> is zero or negative.</summary>
    public static decimal Positive(decimal value, string name, string? code = null)
    {
        Against(value <= 0, $"{name} must be greater than zero.", code ?? "not_positive");
        return value;
    }

    /// <summary>Throws when <paramref name="value"/> is zero or negative.</summary>
    public static int Positive(int value, string name, string? code = null)
    {
        Against(value <= 0, $"{name} must be greater than zero.", code ?? "not_positive");
        return value;
    }

    /// <summary>Throws when <paramref name="value"/> is <see cref="Guid.Empty"/>.</summary>
    public static Guid NotEmpty(Guid value, string name, string? code = null)
    {
        Against(value == Guid.Empty, $"{name} is required.", code ?? "required");
        return value;
    }

    /// <summary>A trimmed, lower-case email address; throws when it is blank or not a single plain address.</summary>
    public static string Email([NotNull] string? value, string name = "Email", string? code = null)
    {
        var email = NotBlank(value, name, code);
        Against(!IsPlainAddress(email), $"{name} is not a valid email address.", code ?? "invalid_email");
        return email.ToLowerInvariant();
    }

    /// <summary>
    /// A lower-case slug of letters, digits and single hyphens, at most 80 characters; throws when it is anything else.
    /// </summary>
    public static string Slug([NotNull] string? value, string name = "Slug", string? code = null)
    {
        var slug = NotBlank(value, name, code).ToLowerInvariant();
        var valid = slug.Length <= 80
                    && slug.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')
                    && slug[0] != '-' && slug[slug.Length - 1] != '-'
                    && slug.IndexOf("--", StringComparison.Ordinal) < 0;
        Against(!valid, $"{name} may only contain lower-case letters, digits and single hyphens.", code ?? "invalid_slug");
        return slug;
    }

    /// <summary>An absolute http(s) URL, or <see langword="null"/> when blank; throws for anything else.</summary>
    public static string? Url(string? value, string name = "URL", string? code = null)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        var valid = Uri.TryCreate(value!.Trim(), UriKind.Absolute, out var uri)
                    && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
        Against(!valid, $"{name} must be an absolute http(s) URL.", code ?? "invalid_url");
        return uri!.ToString();
    }

    private static bool IsPlainAddress(string email)
    {
        try
        {
            return new MailAddress(email).Address == email;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
