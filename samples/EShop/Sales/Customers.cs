using System.Security.Claims;

namespace EShop.Sales;

[Id, Exposed]
public readonly partial record struct CustomerId
{
    /// <summary>The customer that a signed-in user is.</summary>
    public static CustomerId? Of(ClaimsPrincipal user) =>
        user.IsInRole("customer") && Guid.TryParse(user.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) && id != Guid.Empty ? Create(id) : null;
}

public sealed class IsCustomer : IPolicy
{
    public bool Allows(ClaimsPrincipal user) => CustomerId.Of(user) is not null;
}

/// <summary>
/// Customers see what is theirs, and the staff sees all. It holds for every aggregate with a <c>[ScopeKey]</c> of this type, in
/// every module, so no query has to remember it.
/// </summary>
[Adapter<IScope<CustomerId>>]
public sealed class OwnOnly(ICaller caller) : IScope<CustomerId>
{
    public Scope<CustomerId> Current => caller.User.IsInRole("cashier") || caller.User.IsInRole("manager") ? Scope<CustomerId>.All
        : CustomerId.Of(caller.User) is { } customer ? Scope<CustomerId>.Only(customer)
        : Scope<CustomerId>.Only();
}
