using EShop.Modules.Orders.Events;
using EShop.Persistence;

namespace EShop.Modules.Customers.Reactions;

/// <summary>
/// An <see cref="IDomainEventReaction{TEvent, TContext}"/>: runs inside the save that placed the order and is handed
/// the context being saved, so the order and the customer's count are written together, and a failure here rolls the
/// order back too. It isn't registered by hand: <c>AddEShop()</c> (generated for this project)
/// registers every reaction and value-object convention it declares.
/// </summary>
public sealed class CountCustomerOrders : IDomainEventReaction<OrderPlaced, EShopDbContext>
{
    public async Task ReactAsync(OrderPlaced placed, EShopDbContext db, CancellationToken ct)
    {
        var customer = await db.Customers.GetAsync(placed.CustomerId, ct);
        customer.RecordOrder();
    }
}
