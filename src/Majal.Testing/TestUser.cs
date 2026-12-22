using System.Security.Claims;

namespace Majal.Testing;

/// <summary>Somebody who is signed in.</summary>
public static class TestUser
{
    /// <param name="id">What <see cref="ICaller.Id"/> answers.</param>
    public static ClaimsPrincipal Of(string id, params IReadOnlyList<string> roles) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id), .. roles.Select(role => new Claim(ClaimTypes.Role, role))], "Test"));

    public static ClaimsPrincipal InRole(params IReadOnlyList<string> roles) => Of("test", roles);
}
