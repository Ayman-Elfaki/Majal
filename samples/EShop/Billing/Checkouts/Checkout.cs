using EShop.Sales;
using EShop.Sales.Orders;
using EShop.Shared;

namespace EShop.Billing.Checkouts;

/// <summary>
/// The way of an order to its money. The customer's bank has reserved the amount when we hear of a payment; we capture it, or
/// give it back when the order no longer wants it.
/// </summary>
[Workflow]
public closed partial record Checkout
{
    /// <summary>The order's own id, as it has one checkout.</summary>
    public OrderId Id { get; private init; }

    [ScopeKey]
    public CustomerId Customer { get; private init; }

    public Money Amount { get; private init; }

    public DateTimeOffset PayBy { get; private init; }

    [Reacts<OrderPlaced>]
    private static Decision<AwaitingPayment> Begin(OrderPlaced placed, TimeProvider clock) =>
        Start.AwaitingPayment(placed.Order, placed.Customer, placed.Total, clock.GetUtcNow().AddMinutes(30));

    /// <summary>What the gateway said about capturing. The checkout may have moved on while we asked.</summary>
    [Transition]
    public Decision<Checkout> RecordCapture(PaymentId payment, bool isCaptured) => this switch
    {
        Capturing capturing when capturing.Payment == payment => isCaptured ? Any(capturing.Succeed()) : Any(capturing.Decline()),
        // Giving it back may have come before the capture and found nothing, so do it again.
        Releasing releasing when isCaptured => Any(releasing.TryAgain()),
        Released released when isCaptured => Any(released.Reopen()),
        _ => Stay(this),
    };

    [State("awaiting_payment")]
    public sealed partial record AwaitingPayment : Checkout
    {
        [Transition]
        public Decision<Capturing> Capture(PaymentId payment) => Become.Capturing(payment).Raise(new CaptureDue(Id, payment, Amount));

        [Timeout(nameof(PayBy))]
        private Decision<Expired> Expire() => Become.Expired().Raise(new CheckoutExpired(Id));

        /// <summary>Paid at the desk, or not wanted any more.</summary>
        [Reacts<OrderPaid>, Reacts<OrderCancelled>]
        private Decision<Closed> Close() => Become.Closed();
    }

    [State("capturing")]
    public sealed partial record Capturing : Checkout
    {
        public PaymentId Payment { get; private init; }

        [Transition]
        public Decision<Paid> Succeed() => Become.Paid().Raise(new CheckoutPaid(Id, Payment, Amount));

        /// <summary>The customer may try another card, but gets no more time for it.</summary>
        [Transition]
        public Decision<AwaitingPayment> Decline() => Become.AwaitingPayment();

        [Reacts<OrderPaid>, Reacts<OrderCancelled>]
        private Decision<Releasing> Release() => Become.Releasing(1).Raise(new ReleaseDue(Id, Payment, 1));

        /// <summary>Nobody knows whether the gateway did it, so give back what it may have.</summary>
        [Timeout(Minutes = 10)]
        private Decision<Releasing> GiveUp() => Release().Raise(new CheckoutExpired(Id));
    }

    [State("releasing"), Ignores<OrderPaid>, Ignores<OrderCancelled>]
    public sealed partial record Releasing : Checkout
    {
        public PaymentId Payment { get; private init; }

        public int Attempt { get; private init; }

        [Transition, Timeout(Minutes = 5)]
        public Decision<Releasing> TryAgain() => Stay(this with { Attempt = Attempt + 1 }).Raise(new ReleaseDue(Id, Payment, Attempt + 1));

        /// <summary>Only the latest attempt counts: money may have come after an earlier one.</summary>
        [Transition]
        public Decision<Checkout> Finish(int attempt) => attempt == Attempt ? Any(Become.Released()) : Any(Stay(this));
    }

    [State("released", Final = true), Ignores<OrderPaid>, Ignores<OrderCancelled>]
    public sealed partial record Released : Checkout
    {
        public PaymentId Payment { get; private init; }

        public int Attempt { get; private init; }

        /// <summary>Counts on, so that an answer to an earlier attempt cannot end this one.</summary>
        [Transition]
        public Decision<Releasing> Reopen() => (this with { Attempt = Attempt + 1 }).Become.Releasing().Raise(new ReleaseDue(Id, Payment, Attempt + 1));
    }

    [State("paid"), Ignores<OrderPaid>, Ignores<OrderCancelled>]
    public sealed partial record Paid : Checkout;

    [State("expired"), Ignores<OrderPaid>, Ignores<OrderCancelled>]
    public sealed partial record Expired : Checkout;

    [State("closed"), Ignores<OrderPaid>, Ignores<OrderCancelled>]
    public sealed partial record Closed : Checkout;
}

public sealed record CaptureDue(OrderId Order, PaymentId Payment, Money Amount) : IDomainEvent;

public sealed record ReleaseDue(OrderId Order, PaymentId Payment, int Attempt) : IDomainEvent;

public sealed record CheckoutPaid(OrderId Order, PaymentId Payment, Money Amount) : IDomainEvent;

public sealed record CheckoutExpired(OrderId Order) : IDomainEvent;
