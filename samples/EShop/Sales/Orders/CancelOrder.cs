using EShop.Shared;

namespace EShop.Sales.Orders;

/// <summary>Customers can cancel their own orders; for the others there is no such order.</summary>
[Post<IsSignedIn>("/orders/{id}/cancel")]
public static partial class CancelOrder
{
    public sealed record Request(OrderId Id, string? Reason);

    [Handle]
    private static Decision<Order.Cancelled> Handle(Request request, [Load] Order.Open order) => order.Cancel(request.Reason);
}
