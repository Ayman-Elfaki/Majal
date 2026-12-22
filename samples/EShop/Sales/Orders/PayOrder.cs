using EShop.Shared;

namespace EShop.Sales.Orders;

/// <summary>Paid at the desk.</summary>
[Feature]
public static partial class PayOrder
{
    [Post("/orders/{id}/pay"), Authorize<IsCashier>]
    public sealed record Request(OrderId Id, PaymentId Payment, Money Amount, long? Version = null);

    [Handle]
    private static Decision<Order.Paid> Handle(Request request, [Load(Version = nameof(Request.Version))] Order.Open order, TimeProvider clock) =>
        order.Pay(request.Payment, request.Amount, clock.GetUtcNow());

    public sealed record Response(OrderId Id, string State, long Version);

    [Respond]
    private static Response Respond(Order.Paid order) => new(order.Id, "paid", order.Version);
}
