using EShop.Shared;

namespace EShop.Sales.Orders;

/// <summary>Customers can cancel their own orders; for the others there is no such order.</summary>
[Feature]
public static partial class CancelOrder
{
    [Post("/orders/{id}/cancel"), Authorize<IsSignedIn>]
    public sealed record Request(OrderId Id, string? Reason);

    [Handle]
    private static Decision<Order.Cancelled> Handle(Request request, [Load] Order.Open order) => order.Cancel(request.Reason);
}
