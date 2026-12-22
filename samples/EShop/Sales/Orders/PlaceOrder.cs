using System.Security.Claims;
using EShop.Catalog;
using EShop.Shared;

namespace EShop.Sales.Orders;

[Feature]
public static partial class PlaceOrder
{
    [Post("/orders"), Authorize<IsCustomer>]
    public sealed record Request(Address Address, NonEmptyList<Item> Lines);

    public sealed record Item(Sku Sku, Quantity Quantity);

    [Validate]
    private static IEnumerable<Invalid> Check(Request request)
    {
        if (request.Lines.DistinctBy(line => line.Sku).Count() < request.Lines.Count)
            yield return new Invalid("lines", "sku_repeated", "Put each SKU on one line only.");
    }

    [Handle]
    private static async Task<Decision<Order.Open>> Handle(Request request, Shelf shelf, ClaimsPrincipal user, CancellationToken ct)
    {
        var offers = await shelf.OffersAsync(request.Lines.Select(line => line.Sku), ct);
        if (request.Lines.FirstOrDefault(line => !offers.ContainsKey(line.Sku)) is { } unknown) return new Refused("sku_unknown", $"We do not sell {unknown.Sku}.");
        var lines = NonEmptyList<OrderLine>.TryFrom(request.Lines.Select(line => (line.Quantity, Offer: offers[line.Sku]))
            .Select(line => new OrderLine(line.Offer.Product, line.Offer.Sku, line.Offer.Name, line.Quantity, line.Offer.Price)));
        return Order.Place(CustomerId.Of(user)!.Value, request.Address, lines!);
    }
}
