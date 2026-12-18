using System;

namespace Majal;

/// <summary>
/// A business rule was violated. Web hosts usually map it to HTTP 422 with a problem-details body.
/// </summary>
public class DomainException : Exception
{
    /// <summary>The code used when none is given.</summary>
    public const string DefaultCode = "domain_rule";

    /// <summary>Creates the exception.</summary>
    /// <param name="message">What went wrong, for logs and developers.</param>
    /// <param name="code">A stable, machine-readable code that front ends can translate.</param>
    public DomainException(string message, string? code = null)
        : base(message)
    {
        Code = code ?? DefaultCode;
    }

    /// <summary>Gets the stable, machine-readable error code that front ends can translate.</summary>
    public string Code { get; }

    /// <summary>Gets what front ends need to explain the violation, such as the cases a rule failed on.</summary>
    public object? Details { get; set; }
}

/// <summary>
/// The caller may not perform the operation, such as a cashier voiding a paid invoice. Usually mapped to HTTP 403. The
/// default code is <c>forbidden</c>.
/// </summary>
public class ForbiddenException(string message, string? code = null)
    : DomainException(message, code ?? "forbidden");

/// <summary>
/// A write to a row outside the current data scope, such as a branch-restricted user saving another branch's row.
/// Thrown on save by the EF Core integration; usually mapped to HTTP 403. The code is <c>out_of_scope</c>.
/// </summary>
public sealed class ScopeViolationException(string message) : ForbiddenException(message, "out_of_scope");

/// <summary>
/// The operation conflicts with the current state, such as a slot taken concurrently. Usually mapped to HTTP 409.
/// </summary>
public sealed class ConflictException(string message, string? code = null)
    : DomainException(message, code ?? "conflict");

/// <summary>
/// The requested resource does not exist, or the caller may not see it. Usually mapped to HTTP 404.
/// </summary>
public sealed class NotFoundException(string resource, object key)
    : Exception($"{resource} '{key}' was not found.")
{
    /// <summary>Gets the name of the missing resource, such as the entity type.</summary>
    public string Resource { get; } = resource;

    /// <summary>Gets the key that was looked up.</summary>
    public object Key { get; } = key;

    /// <summary>Creates the exception for entity type <typeparamref name="T"/>.</summary>
    public static NotFoundException For<T>(object key) => new(typeof(T).Name, key);
}
