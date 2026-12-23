using System.Security.Claims;

namespace Majal;

/// <summary>Who may use an endpoint: <see cref="Anyone"/>, or those that a policy allows.</summary>
public interface IAccessRule;

/// <summary>An <see cref="IPolicy"/> or an <see cref="IPolicy{TAggregate}"/>.</summary>
public interface IRestriction : IAccessRule;

/// <summary>Everybody, signed in or not. It stands alone: together with a policy it would mean nothing.</summary>
public sealed class Anyone : IAccessRule
{
    private Anyone()
    {
    }
}

/// <summary>Decides who may use a feature. Its constructor can take services.</summary>
public interface IPolicy : IRestriction
{
    bool Allows(ClaimsPrincipal user);
}

/// <summary>
/// Decides who may use a feature on one aggregate, like only its owner. It is asked once the aggregate is loaded, before its
/// state and version are looked at. Its constructor can take services.
/// </summary>
public interface IPolicy<in TAggregate> : IRestriction
    where TAggregate : class
{
    bool Allows(ClaimsPrincipal user, TAggregate aggregate);
}

/// <summary>An input field that is missing or wrong.</summary>
/// <param name="Field">The path of the field in the request, like <c>lines[0].quantity</c>.</param>
public sealed record Invalid(string Field, string Code, string Message);
