using EShop.Modules.Orders.Events;
using EShop.Persistence;

namespace EShop.Modules.Customers.Reactions;

/// <summary>
/// An <see cref="IDomainEventReaction{TEvent}"/>: runs inside the save that placed the order, so the order and the
/// customer's count are written together, and a failure here rolls the order back too. It isn't registered by hand:
/// <c>AddEShopDomainEventReactions()</c> (generated for this project) registers every reaction it declares.
/// </summary>
public sealed class CountCustomerOrders(EShopDbContext db) : IDomainEventReaction<OrderPlaced>
{
    public async Task ReactAsync(OrderPlaced placed, CancellationToken ct)
    {
        var customer = await db.Customers.GetAsync(placed.CustomerId, ct);
        customer.RecordOrder();
    }
}
