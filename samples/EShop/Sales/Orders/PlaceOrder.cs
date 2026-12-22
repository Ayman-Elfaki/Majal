namespace EShop.Sales.Orders;

[Feature]
public static partial class PlaceOrder
{
    [Post("/orders"), Public]
    public sealed record Request(Address Address, NonEmptyList<OrderLine> Lines);

    [Validate]
    private static IEnumerable<Invalid> Check(Request request)
    {
        if (request.Lines.DistinctBy(line => line.Sku).Count() < request.Lines.Count)
            yield return new Invalid("lines", "sku_repeated", "Put each SKU on one line only.");
    }

    [Handle]
    private static Decision<Order.Open> Handle(Request request) => Order.Place(request.Address, request.Lines);
}
