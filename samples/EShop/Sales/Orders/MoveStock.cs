using EShop.Catalog;

namespace EShop.Sales.Orders;

/// <summary>An order and its stock change in one commit: when something is sold out, there is no order either.</summary>
[Feature]
public static partial class TakeStock
{
    [Reacts<OrderPlaced>]
    private static Task<Refused?> Handle(OrderPlaced placed, Shelf shelf, CancellationToken ct) => shelf.TakeAsync(placed.Lines.ToGoods(), ct);
}

[Feature]
public static partial class ReturnStock
{
    [Reacts<OrderCancelled>]
    private static Task<Refused?> Handle(OrderCancelled cancelled, Shelf shelf, CancellationToken ct) => shelf.PutBackAsync(cancelled.Lines.ToGoods(), ct);
}

internal static class OrderLines
{
    public static IEnumerable<Goods> ToGoods(this IEnumerable<OrderLine> lines) => lines.Select(line => new Goods(line.Product, line.Sku, line.Quantity));
}
