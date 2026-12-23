using EShop.Catalog;

namespace EShop.Sales.Orders;

/// <summary>An order and its stock change in one commit: when something is sold out, there is no order either.</summary>
[Reacts<OrderPlaced>]
public static partial class TakeStock
{
    [Handle]
    private static Task<Refused?> Handle(OrderPlaced placed, Shelf shelf, CancellationToken ct) => shelf.TakeAsync(placed.Lines.ToGoods(), ct);
}

[Reacts<OrderCancelled>]
public static partial class ReturnStock
{
    [Handle]
    private static Task<Refused?> Handle(OrderCancelled cancelled, Shelf shelf, CancellationToken ct) => shelf.PutBackAsync(cancelled.Lines.ToGoods(), ct);
}

internal static class OrderLines
{
    public static IEnumerable<Goods> ToGoods(this IEnumerable<OrderLine> lines) => lines.Select(line => new Goods(line.Product, line.Sku, line.Quantity));
}
