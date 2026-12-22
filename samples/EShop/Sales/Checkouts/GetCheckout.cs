using EShop.Sales.Orders;
using Microsoft.EntityFrameworkCore;

namespace EShop.Sales.Checkouts;

[Feature]
public static partial class GetCheckout
{
    [Get("/orders/{id}/checkout"), Public]
    public sealed record Request(OrderId Id);

    public sealed record Response(string State, Money Amount, DateTimeOffset PayBy);

    [Handle]
    private static Task<Response?> Handle(Request request, IQueryable<CheckoutRow> checkouts, CancellationToken ct) => checkouts
        .Where(c => c.Id == request.Id)
        .Select(c => new Response(c.State, c.Amount, c.PayBy))
        .FirstOrDefaultAsync(ct);
}
