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

    /// <summary>
    /// The value, trimmed; throws when it is blank (code <c>required</c>) or longer than <paramref name="maxLength"/>
    /// (<paramref name="code"/>, or <c>too_long</c>).
    /// </summary>
    public static string MaxLength([NotNull] string? value, int maxLength, string name, string? code = null)
    {
        var text = NotBlank(value, name);
        Against(text.Length > maxLength, $"{name} is at most {maxLength} characters.", code ?? "too_long");
        return text;
    }

    /// <summary>
    /// An enum value that is one of the declared members (a cast or deserialized number may not be). For a
    /// <see cref="FlagsAttribute"/> enum, any combination of declared members is valid.
    /// </summary>
    public static T Defined<T>(T value, string name, string? code = null)
        where T : struct, Enum
    {
        Against(!IsDefined(value), $"{name} is not valid.", code ?? "invalid");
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

    /// <summary>
    /// A trimmed, lower-case email address; throws when it is blank or not a single plain address whose domain has a
    /// dot (so <c>a@b</c> is refused).
    /// </summary>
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

    /// <summary>
    /// An absolute http(s) URL, percent-encoded (<see cref="Uri.AbsoluteUri"/>), or <see langword="null"/> when blank;
    /// throws for anything else.
    /// </summary>
    public static string? Url(string? value, string name = "URL", string? code = null)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        var valid = Uri.TryCreate(value!.Trim(), UriKind.Absolute, out var uri)
                    && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
        Against(!valid, $"{name} must be an absolute http(s) URL.", code ?? "invalid_url");
        // AbsoluteUri keeps percent-encoding (ToString() would decode %20 into a space).
        return uri!.AbsoluteUri;
    }

    private static bool IsDefined<T>(T value)
        where T : struct, Enum
    {
#if NET11_0_OR_GREATER
        if (Enum.IsDefined<T>(value)) return true;
        if (!typeof(T).IsDefined(typeof(FlagsAttribute), false)) return false;

        // A [Flags] value is valid when every bit it sets belongs to a defined member.
        ulong all = 0;
        foreach (var member in Enum.GetValues<T>()) all |= Bits(member);
        var bits = Bits(value);
        return (bits & ~all) == 0;
#else
        var type = typeof(T);
        if (Enum.IsDefined(type, value)) return true;
        if (!type.IsDefined(typeof(FlagsAttribute), false)) return false;

        // A [Flags] value is valid when every bit it sets belongs to a defined member.
        ulong all = 0;
        foreach (var member in Enum.GetValues(type)) all |= Bits(member);
        var bits = Bits(value);
        return (bits & ~all) == 0;
#endif
    }

    private static ulong Bits(object value) => Type.GetTypeCode(Enum.GetUnderlyingType(value.GetType())) switch
    {
        TypeCode.UInt64 => Convert.ToUInt64(value),
        TypeCode.UInt32 or TypeCode.UInt16 or TypeCode.Byte => Convert.ToUInt64(value),
        _ => unchecked((ulong)Convert.ToInt64(value)),
    };

    private static bool IsPlainAddress(string email)
    {
        var at = email.LastIndexOf('@');
        var domain = at < 0 ? string.Empty : email.Substring(at + 1);
        if (domain.IndexOf('.') <= 0 || domain[domain.Length - 1] == '.') return false;

        try
        {
            return new MailAddress(email).Address == email;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// Non-throwing equivalents of <see cref="Guard"/> that return a <see cref="DomainError"/> or
    /// <see cref="Outcome{T}"/> instead of throwing <see cref="DomainException"/>.
    /// </summary>
    public static class Check
    {
        /// <summary>Returns a <see cref="DomainError"/> when <paramref name="condition"/> is true; otherwise <see langword="null"/>.</summary>
        public static DomainError? Against(bool condition, string message, string? code = null) =>
            condition ? new DomainError(code ?? "domain_rule", message) : null;

        /// <summary>The value, trimmed, or a <see cref="DomainError"/> when null or blank.</summary>
        public static Outcome<string> NotBlank(string? value, string name, string? code = null) =>
            string.IsNullOrWhiteSpace(value)
                ? new DomainError(code ?? "required", $"{name} is required.")
                : value!.Trim();

        /// <summary>
        /// The value, trimmed, or a <see cref="DomainError"/> when blank (code <c>required</c>) or longer than
        /// <paramref name="maxLength"/> (<paramref name="code"/>, or <c>too_long</c>).
        /// </summary>
        public static Outcome<string> MaxLength(string? value, int maxLength, string name, string? code = null)
        {
            if (string.IsNullOrWhiteSpace(value))
                return new DomainError("required", $"{name} is required.");

            var text = value!.Trim();
            return text.Length > maxLength
                ? new DomainError(code ?? "too_long", $"{name} is at most {maxLength} characters.")
                : text;
        }

        /// <summary>The enum value when declared (or valid <see cref="FlagsAttribute"/> combination), else a <see cref="DomainError"/>.</summary>
        public static Outcome<T> Defined<T>(T value, string name, string? code = null)
            where T : struct, Enum =>
            IsDefined(value)
                ? value
                : new DomainError(code ?? "invalid", $"{name} is not valid.");

        /// <summary>The value when zero or positive, else a <see cref="DomainError"/>.</summary>
        public static Outcome<decimal> NotNegative(decimal value, string name, string? code = null) =>
            value < 0
                ? new DomainError(code ?? "negative", $"{name} cannot be negative.")
                : value;

        /// <summary>The value when zero or positive, else a <see cref="DomainError"/>.</summary>
        public static Outcome<int> NotNegative(int value, string name, string? code = null) =>
            value < 0
                ? new DomainError(code ?? "negative", $"{name} cannot be negative.")
                : value;

        /// <summary>The value when strictly positive, else a <see cref="DomainError"/>.</summary>
        public static Outcome<decimal> Positive(decimal value, string name, string? code = null) =>
            value <= 0
                ? new DomainError(code ?? "not_positive", $"{name} must be greater than zero.")
                : value;

        /// <summary>The value when strictly positive, else a <see cref="DomainError"/>.</summary>
        public static Outcome<int> Positive(int value, string name, string? code = null) =>
            value <= 0
                ? new DomainError(code ?? "not_positive", $"{name} must be greater than zero.")
                : value;

        /// <summary>The id when non-empty, else a <see cref="DomainError"/>.</summary>
        public static Outcome<Guid> NotEmpty(Guid value, string name, string? code = null) =>
            value == Guid.Empty
                ? new DomainError(code ?? "required", $"{name} is required.")
                : value;

        /// <summary>The trimmed, lower-case email address, or a <see cref="DomainError"/>.</summary>
        public static Outcome<string> Email(string? value, string name = "Email", string? code = null)
        {
            if (string.IsNullOrWhiteSpace(value))
                return new DomainError(code ?? "required", $"{name} is required.");

            var email = value!.Trim();
            return IsPlainAddress(email)
                ? email.ToLowerInvariant()
                : new DomainError(code ?? "invalid_email", $"{name} is not a valid email address.");
        }

        /// <summary>The trimmed, lower-case slug, or a <see cref="DomainError"/>.</summary>
        public static Outcome<string> Slug(string? value, string name = "Slug", string? code = null)
        {
            if (string.IsNullOrWhiteSpace(value))
                return new DomainError(code ?? "required", $"{name} is required.");

            var slug = value!.Trim().ToLowerInvariant();
            var valid = slug.Length <= 80
                        && slug.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')
                        && slug[0] != '-' && slug[slug.Length - 1] != '-'
                        && slug.IndexOf("--", StringComparison.Ordinal) < 0;
            return valid
                ? slug
                : new DomainError(code ?? "invalid_slug", $"{name} may only contain lower-case letters, digits and single hyphens.");
        }

        /// <summary>An absolute http(s) URL, percent-encoded, <see langword="null"/> when blank, or a <see cref="DomainError"/>.</summary>
        public static Outcome<string?> Url(string? value, string name = "URL", string? code = null)
        {
            if (string.IsNullOrWhiteSpace(value)) return new Outcome<string?>(default(string?));

            var valid = Uri.TryCreate(value!.Trim(), UriKind.Absolute, out var uri)
                        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
            return valid
                ? uri!.AbsoluteUri
                : new DomainError(code ?? "invalid_url", $"{name} must be an absolute http(s) URL.");
        }

        /// <summary>
        /// Validates an optional http(s) URL without wrapping <see langword="null"/> in <see cref="Outcome{T}"/>,
        /// setting <paramref name="result"/> to the percent-encoded <see cref="Uri.AbsoluteUri"/> or <see langword="null"/> when blank.
        /// </summary>
        public static DomainError? Url(string? value, out string? result, string name = "URL", string? code = null)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                result = null;
                return null;
            }

            if (Uri.TryCreate(value!.Trim(), UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
            {
                result = uri.AbsoluteUri;
                return null;
            }

            result = null;
            return new DomainError(code ?? "invalid_url", $"{name} must be an absolute http(s) URL.");
        }
    }
}
