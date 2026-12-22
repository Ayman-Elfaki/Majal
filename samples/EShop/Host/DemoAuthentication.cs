using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace EShop;

/// <summary>
/// Trusts the headers <c>X-Demo-Role</c> and <c>X-Demo-User</c>, so the sample runs without an identity provider. Never do this
/// for real.
/// </summary>
internal sealed class DemoAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (Request.Headers["X-Demo-Role"].ToString() is not { Length: > 0 } role) return Task.FromResult(AuthenticateResult.NoResult());
        List<Claim> claims = [new Claim(ClaimTypes.Role, role)];
        if (Request.Headers["X-Demo-User"].ToString() is { Length: > 0 } id) claims.Add(new Claim(ClaimTypes.NameIdentifier, id));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name)), Scheme.Name)));
    }
}

internal static class DemoAuthenticationExtensions
{
    public static void AddDemoAuthentication(this IServiceCollection services) =>
        services.AddAuthentication("Demo").AddScheme<AuthenticationSchemeOptions, DemoAuthentication>("Demo", null);
}
