namespace EShop.Sales.Orders;

[Feature]
public static partial class CancelOrder
{
    [Post("/orders/{id}/cancel"), Authorize<IsCashier>]
    public sealed record Request(OrderId Id, string? Reason);

    [Handle]
    private static Decision<Order.Cancelled> Handle(Request request, [Load] Order.Open order) => order.Cancel(request.Reason);
}
