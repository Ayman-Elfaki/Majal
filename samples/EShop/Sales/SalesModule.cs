using System.Security.Claims;

namespace EShop.Sales;

[Module("sales")]
public sealed partial class SalesModule;

public sealed class IsCashier : IPolicy
{
    public bool Allows(ClaimsPrincipal user) => user.IsInRole("cashier");
}
