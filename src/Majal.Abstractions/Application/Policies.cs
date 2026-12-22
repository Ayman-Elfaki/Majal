using System.Security.Claims;

namespace Majal;

/// <summary>Decides who may use a feature. Its constructor can take services.</summary>
public interface IPolicy
{
    bool Allows(ClaimsPrincipal user);
}

/// <summary>An input field that is missing or wrong.</summary>
/// <param name="Field">The path of the field in the request, like <c>lines[0].quantity</c>.</param>
public sealed record Invalid(string Field, string Code, string Message);
