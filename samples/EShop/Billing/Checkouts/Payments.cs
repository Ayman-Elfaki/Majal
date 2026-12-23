using EShop.Sales.Orders;
using EShop.Shared;

namespace EShop.Billing.Checkouts;

/// <summary>The company that moves the money. A payment's id makes every call safe to repeat.</summary>
public interface IPaymentGateway
{
    /// <summary>Takes the money that is reserved. False when the bank says no.</summary>
    Task<bool> CaptureAsync(PaymentId payment, Money amount, CancellationToken cancellationToken);

    /// <summary>Gives back whatever there is of the payment, reserved or captured.</summary>
    Task ReleaseAsync(PaymentId payment, CancellationToken cancellationToken);
}

/// <summary>A gateway that agrees to everything, so the sample needs none.</summary>
[Service<IPaymentGateway>(Singleton = true)]
public sealed class PretendGateway : IPaymentGateway
{
    public Task<bool> CaptureAsync(PaymentId payment, Money amount, CancellationToken cancellationToken) => Task.FromResult(true);

    public Task ReleaseAsync(PaymentId payment, CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>The shop's payment form reports that the customer's bank has reserved the money.</summary>
[Post<IsSignedIn>("/orders/{id}/checkout")]
public static partial class StartPayment
{
    public sealed record Request(OrderId Id, PaymentId Payment);

    [Handle]
    private static Decision<Checkout.Capturing> Handle(Request request, [Load] Checkout.AwaitingPayment checkout) => checkout.Capture(request.Payment);
}

/// <summary>
/// Only asks and passes the answer on. While it asks, the order can be cancelled or the time run out, so the answer needs a
/// look of its own at where the checkout is by then.
/// </summary>
[On<CaptureDue>]
public static partial class CapturePayment
{
    [Handle]
    private static async Task Handle(CaptureDue due, IPaymentGateway gateway, IJobs jobs, CancellationToken ct) =>
        jobs.Enqueue(new RecordCapture.Input(due.Order, due.Payment, await gateway.CaptureAsync(due.Payment, due.Amount, ct)));
}

[Job]
public static partial class RecordCapture
{
    public sealed partial record Input(OrderId Order, PaymentId Payment, bool IsCaptured);

    [Handle]
    private static Decision<Checkout> Handle(Input input, [Load] Checkout checkout) => checkout.RecordCapture(input.Payment, input.IsCaptured);
}

[On<ReleaseDue>]
public static partial class ReleasePayment
{
    [Handle]
    private static async Task Handle(ReleaseDue due, IPaymentGateway gateway, IJobs jobs, CancellationToken ct)
    {
        await gateway.ReleaseAsync(due.Payment, ct);
        jobs.Enqueue(new RecordRelease.Input(due.Order, due.Attempt));
    }
}

[Job]
public static partial class RecordRelease
{
    public sealed partial record Input(OrderId Order, int Attempt);

    [Handle]
    private static Decision<Checkout> Handle(Input input, [Load] Checkout.Releasing checkout) => checkout.Finish(input.Attempt);
}

/// <summary>The order is paid in the same commit as its checkout, or neither is.</summary>
[Reacts<CheckoutPaid>]
public static partial class PayOrderOnline
{
    [Handle]
    private static Task<Refused?> Handle(CheckoutPaid paid, OrderDesk orders, CancellationToken ct) => orders.PayAsync(paid.Order, paid.Payment, paid.Amount, ct);
}

[Reacts<CheckoutExpired>]
public static partial class CancelUnpaidOrder
{
    [Handle]
    private static Task<Refused?> Handle(CheckoutExpired expired, OrderDesk orders, CancellationToken ct) => orders.CancelAsync(expired.Order, "It was not paid in time.", ct);
}
