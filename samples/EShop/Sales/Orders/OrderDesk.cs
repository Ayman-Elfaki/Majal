using EShop.Shared;

namespace EShop.Sales.Orders;

/// <summary>
/// What other modules can do with an order. Its answers are those of the features here: an order that is not there, or not open
/// any more, is a refusal, and it takes the caller's commit with it.
/// </summary>
[Service, Exposed]
public sealed class OrderDesk(IRepository<Order> orders, TimeProvider clock)
{
    public Task<Refused?> PayAsync(OrderId id, PaymentId payment, Money amount, CancellationToken cancellationToken) =>
        orders.ChangeAsync(id, (Order.Open order) => order.Pay(payment, amount, clock.GetUtcNow()), cancellationToken);

    public Task<Refused?> CancelAsync(OrderId id, string reason, CancellationToken cancellationToken) =>
        orders.ChangeAsync(id, (Order.Open order) => order.Cancel(reason), cancellationToken);
}
