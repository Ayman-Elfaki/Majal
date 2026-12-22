using Microsoft.EntityFrameworkCore;

namespace EShop.Sales.Orders;

[Feature]
public static partial class GetOrder
{
    [Get("/orders/{id}"), Public]
    public sealed record Request(OrderId Id);

    public sealed record Response(OrderId Id, string State, long Version, IReadOnlyList<OrderLine>? Lines, Payment? Payment);

    [Handle]
    private static Task<Response?> Handle(Request request, IQueryable<OrderRow> orders, CancellationToken ct) => orders
        .Where(o => o.Id == request.Id)
        .Select(o => new Response(o.Id, o.State, o.Version, o.Lines, o.Payment))
        .FirstOrDefaultAsync(ct);
}
