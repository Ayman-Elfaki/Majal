using System.Security.Claims;

namespace EShop.Shared;

public sealed class IsSignedIn : IPolicy
{
    public bool Allows(ClaimsPrincipal user) => user.Identity?.IsAuthenticated == true;
}

public sealed class IsCashier : IPolicy
{
    public bool Allows(ClaimsPrincipal user) => user.IsInRole("cashier");
}

public sealed class IsManager : IPolicy
{
    public bool Allows(ClaimsPrincipal user) => user.IsInRole("manager");
}
