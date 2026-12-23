using EShop.Sales;
using EShop.Sales.Orders;
using EShop.Shared;
using Microsoft.EntityFrameworkCore;

namespace EShop.Billing.Receipts;

[Id]
public readonly partial record struct ReceiptId;

/// <summary>
/// An aggregate without a lifecycle: a sealed record with no states. An order has one, also when the event that it follows
/// comes twice.
/// </summary>
[Aggregate, Auditable, Unique(nameof(Receipt.Order))]
public sealed partial record Receipt
{
    public ReceiptId Id { get; private init; }

    public OrderId Order { get; private init; }

    [ScopeKey]
    public CustomerId Customer { get; private init; }

    public Money Amount { get; private init; }

    [Factory]
    public static Decision<Receipt> Issue(OrderId order, CustomerId customer, Money amount) => Start.New(ReceiptId.New(), order, customer, amount);
}

/// <summary>Issues a receipt once an order is paid.</summary>
[Feature]
public static partial class IssueReceipt
{
    [On<OrderPaid>]
    private static Decision<Receipt> Handle(OrderPaid paid) => Receipt.Issue(paid.Order, paid.Customer, paid.Amount);
}

[Feature]
public static partial class ListReceipts
{
    [Get("/receipts"), Authorize<IsSignedIn>]
    public sealed record Request(string? After = null, string? Before = null, int Size = 20);

    public sealed record Item(ReceiptId Id, OrderId Order, Money Amount, DateTimeOffset At);

    [Handle]
    private static Task<Answer<Page<Item>>> Handle(Request request, IQueryable<ReceiptRow> receipts, CancellationToken ct) =>
        receipts.ToPageAsync(new PageRequest(request.After, request.Before, request.Size), r => new Item(r.Id, r.Order, r.Amount, r.CreatedAt), ct);
}
