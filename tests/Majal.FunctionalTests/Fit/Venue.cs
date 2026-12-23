using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace Majal.FunctionalTests.Fit;

/// <summary>
/// Three aggregates of a real booking system (desk orders, stock and coupons) in the DSL. They are here to show what it
/// has to be able to say, and that all of it is stored.
/// </summary>
[Module("venue")]
public sealed partial class VenueModule;

[Include<VenueModule>]
public sealed class VenueDb(DbContextOptions<VenueDb> options) : MajalDbContext(options);

[Id]
public readonly partial record struct BranchId;

[Id]
public readonly partial record struct CustomerId;

[Id]
public readonly partial record struct ItemId;

[Id]
public readonly partial record struct InvoiceId;

[ValueObject<decimal>]
public sealed partial record Money
{
    [Normalize]
    private static decimal Round(decimal value) => Math.Round(value, 2);

    [Rule]
    private static Refused? NotNegative(decimal value) => value >= 0 ? null : new Refused("money_negative", "An amount cannot be negative.");
}

[ValueObject<string>]
public sealed partial record Reason
{
    [Normalize]
    private static string Trim(string value) => value.Trim();

    [Rule]
    private static Refused? HasLength(string value) => value.Length is > 0 and <= 300 ? null : new Refused("reason_length", "A reason has 1 to 300 characters.");
}

/// <summary>Staff work in the branches of their claims; managers in all.</summary>
public sealed class StaffBranches(ICaller caller) : IScope<BranchId>
{
    public Scope<BranchId> Current => caller.User.IsInRole("manager")
        ? Scope<BranchId>.All
        : Scope<BranchId>.Only([.. caller.User.FindAll("branch").Select(c => BranchId.Create(Guid.Parse(c.Value)))]);
}

public sealed class IsStaff : IPolicy
{
    public bool Allows(ClaimsPrincipal user) => user.Identity?.IsAuthenticated == true;
}
