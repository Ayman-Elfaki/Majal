using System.Security.Claims;

namespace Majal;

/// <summary>What <see cref="AuthorizeAttribute{TPolicy}"/> takes: an <see cref="IPolicy"/> or an <see cref="IPolicy{TAggregate}"/>.</summary>
public interface IAccessRule;

/// <summary>Decides who may use a feature. Its constructor can take services.</summary>
public interface IPolicy : IAccessRule
{
    bool Allows(ClaimsPrincipal user);
}

/// <summary>
/// Decides who may use a feature on one aggregate, like only its owner. It is asked once the aggregate is loaded, before its
/// state and version are looked at. Its constructor can take services.
/// </summary>
public interface IPolicy<in TAggregate> : IAccessRule
    where TAggregate : class
{
    bool Allows(ClaimsPrincipal user, TAggregate aggregate);
}

/// <summary>An input field that is missing or wrong.</summary>
/// <param name="Field">The path of the field in the request, like <c>lines[0].quantity</c>.</param>
public sealed record Invalid(string Field, string Code, string Message);
