namespace EShop.Sales.Orders;

/// <summary>An order. What can be done with it depends on its state, and the compiler knows which.</summary>
[Aggregate]
public closed partial record Order
{
    public const int MaxLines = 50;

    public OrderId Id { get; private init; }

    public Address Address { get; private init; }

    [Factory]
    public static Decision<Open> Place(Address address, NonEmptyList<OrderLine> lines) =>
        Start.Open(OrderId.New(), address, lines).Raise(order => new OrderPlaced(order.Id, order.Total));

    [State("open")]
    public sealed partial record Open : Order
    {
        public NonEmptyList<OrderLine> Lines { get; private init; }

        public Money Total => Money.Create(Lines.Sum(line => line.Price.Value * line.Quantity.Value));

        [Transition]
        public Decision<Open> AddLine(OrderLine line) => Stay(this with { Lines = Lines.Add(line) });

        [Transition]
        public Decision<Paid> Pay(PaymentId payment, Money amount, DateTimeOffset now) => amount == Total
            ? Become.Paid(new Payment(payment, amount, now)).Raise(new OrderPaid(Id, amount))
            : Refuse("wrong_amount", $"The order costs {Total}.");

        [Transition]
        public Decision<Cancelled> Cancel(string? reason) => Become.Cancelled(reason).Raise(new OrderCancelled(Id));

        [Invariant]
        private Refused? HasRoom() => Lines.Count > MaxLines ? Refuse("order_full", $"An order has at most {MaxLines} lines.") : null;
    }

    [State("paid")]
    public sealed partial record Paid : Order
    {
        public NonEmptyList<OrderLine> Lines { get; private init; }

        public Payment Payment { get; private init; }
    }

    [State("cancelled")]
    public sealed partial record Cancelled : Order
    {
        public string? Reason { get; private init; }
    }
}

[Exposed]
public sealed record OrderPlaced(OrderId Order, Money Total) : IDomainEvent;

public sealed record OrderPaid(OrderId Order, Money Amount) : IDomainEvent;

[Exposed]
public sealed record OrderCancelled(OrderId Order) : IDomainEvent;
