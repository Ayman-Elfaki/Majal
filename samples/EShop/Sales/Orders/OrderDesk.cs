using EShop.Shared;

namespace EShop.Sales.Orders;

/// <summary>
/// What other modules can do with an order. Its answers are those of the features here: an order that is not there, or not open
/// any more, is a refusal, and it takes the caller's commit with it.
/// </summary>
[Service, Exposed]
public sealed class OrderDesk(IRepository<Order, OrderId> orders, TimeProvider clock)
{
    public Task<Refused?> PayAsync(OrderId id, PaymentId payment, Money amount, CancellationToken cancellationToken) =>
        ChangeAsync(id, order => order.Pay(payment, amount, clock.GetUtcNow()), cancellationToken);

    public Task<Refused?> CancelAsync(OrderId id, string reason, CancellationToken cancellationToken) =>
        ChangeAsync(id, order => order.Cancel(reason), cancellationToken);

    private async Task<Refused?> ChangeAsync<TState>(OrderId id, Func<Order.Open, Decision<TState>> change, CancellationToken cancellationToken)
        where TState : Order =>
        await orders.FindAsync(id, cancellationToken) switch
        {
            null => new Refused("order_not_found", "There is no such order.", RefusalKind.NotFound),
            Order.Open open => orders.Save(change(open)).IsAccepted(out _, out var refusal) ? null : refusal,
            _ => new Refused("order_not_open", "The order is not open.", RefusalKind.Conflict),
        };
}
