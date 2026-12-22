using EShop.Sales.Orders;
using EShop.Shared;
using Microsoft.EntityFrameworkCore;

namespace EShop.Billing.Checkouts;

[Feature]
public static partial class GetCheckout
{
    [Get("/orders/{id}/checkout"), Authorize<IsSignedIn>]
    public sealed record Request(OrderId Id);

    public sealed record Response(string State, Money Amount, DateTimeOffset PayBy);

    [Handle]
    private static Task<Response?> Handle(Request request, IQueryable<CheckoutRow> checkouts, CancellationToken ct) => checkouts
        .Where(c => c.Id == request.Id)
        .Select(c => new Response(c.State, c.Amount, c.PayBy))
        .FirstOrDefaultAsync(ct);
}
