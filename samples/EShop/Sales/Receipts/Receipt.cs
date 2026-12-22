using EShop.Sales.Orders;

namespace EShop.Sales.Receipts;

[Id]
public readonly partial record struct ReceiptId;

/// <summary>An aggregate without a lifecycle: a sealed record with no states.</summary>
[Aggregate]
public sealed partial record Receipt
{
    public ReceiptId Id { get; private init; }

    public OrderId Order { get; private init; }

    public Money Amount { get; private init; }

    [Factory]
    public static Decision<Receipt> Issue(OrderId order, Money amount) => Start.New(ReceiptId.New(), order, amount);
}

/// <summary>Issues a receipt once an order is paid.</summary>
[Feature]
public static partial class IssueReceipt
{
    [On<OrderPaid>]
    private static Decision<Receipt> Handle(OrderPaid paid) => Receipt.Issue(paid.Order, paid.Amount);
}
