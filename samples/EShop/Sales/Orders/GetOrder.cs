using EShop.Shared;
using Microsoft.EntityFrameworkCore;

namespace EShop.Sales.Orders;

[Feature]
public static partial class GetOrder
{
    [Get("/orders/{id}"), Authorize<IsSignedIn>]
    public sealed record Request(OrderId Id);

    public sealed record Response(OrderId Id, string State, long Version, DateTimeOffset PlacedAt, Address Address, IReadOnlyList<OrderLine>? Lines, Payment? Payment, string? Reason);

    [Handle]
    private static Task<Response?> Handle(Request request, IQueryable<OrderRow> orders, CancellationToken ct) => orders
        .Where(o => o.Id == request.Id)
        .Select(o => new Response(o.Id, o.State, o.Version, o.CreatedAt, o.Address, o.Lines, o.Payment, o.Reason))
        .FirstOrDefaultAsync(ct);
}

[Feature]
public static partial class ListOrders
{
    [Get("/orders"), Authorize<IsSignedIn>]
    public sealed record Request(string? State = null, string? After = null, string? Before = null, int Size = 20);

    public sealed record Item(OrderId Id, string State, DateTimeOffset PlacedAt, string City);

    [Handle]
    private static Task<Answer<Page<Item>>> Handle(Request request, IQueryable<OrderRow> orders, CancellationToken ct) => orders
        .Where(o => request.State == null || o.State == request.State)
        .ToPageAsync(new PageRequest(request.After, request.Before, request.Size), o => new Item(o.Id, o.State, o.CreatedAt, o.Address.City), ct);
}
