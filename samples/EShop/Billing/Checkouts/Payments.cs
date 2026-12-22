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
[Adapter<IPaymentGateway>(Singleton = true)]
public sealed class PretendGateway : IPaymentGateway
{
    public Task<bool> CaptureAsync(PaymentId payment, Money amount, CancellationToken cancellationToken) => Task.FromResult(true);

    public Task ReleaseAsync(PaymentId payment, CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>The shop's payment form reports that the customer's bank has reserved the money.</summary>
[Feature]
public static partial class StartPayment
{
    [Post("/orders/{id}/checkout"), Authorize<IsSignedIn>]
    public sealed record Request(OrderId Id, PaymentId Payment);

    [Handle]
    private static Decision<Checkout.Capturing> Handle(Request request, [Load] Checkout.AwaitingPayment checkout) => checkout.Capture(request.Payment);
}

/// <summary>
/// Only asks and passes the answer on. While it asks, the order can be cancelled or the time run out, so the answer needs a
/// look of its own at where the checkout is by then.
/// </summary>
[Feature]
public static partial class CapturePayment
{
    [On<CaptureDue>]
    private static async Task Handle(CaptureDue due, IPaymentGateway gateway, IJobs jobs, CancellationToken ct) =>
        jobs.Enqueue(new RecordCapture.Input(due.Order, due.Payment, await gateway.CaptureAsync(due.Payment, due.Amount, ct)));
}

[Feature]
public static partial class RecordCapture
{
    [Job]
    public sealed partial record Input(OrderId Order, PaymentId Payment, bool IsCaptured);

    [Handle]
    private static Decision<Checkout> Handle(Input input, [Load] Checkout checkout) => checkout.RecordCapture(input.Payment, input.IsCaptured);
}

[Feature]
public static partial class ReleasePayment
{
    [On<ReleaseDue>]
    private static async Task Handle(ReleaseDue due, IPaymentGateway gateway, IJobs jobs, CancellationToken ct)
    {
        await gateway.ReleaseAsync(due.Payment, ct);
        jobs.Enqueue(new RecordRelease.Input(due.Order, due.Attempt));
    }
}

[Feature]
public static partial class RecordRelease
{
    [Job]
    public sealed partial record Input(OrderId Order, int Attempt);

    [Handle]
    private static Decision<Checkout> Handle(Input input, [Load] Checkout.Releasing checkout) => checkout.Finish(input.Attempt);
}

/// <summary>The order is paid in the same commit as its checkout, or neither is.</summary>
[Feature]
public static partial class PayOrderOnline
{
    [Reacts<CheckoutPaid>]
    private static Task<Refused?> Handle(CheckoutPaid paid, OrderDesk orders, CancellationToken ct) => orders.PayAsync(paid.Order, paid.Payment, paid.Amount, ct);
}

[Feature]
public static partial class CancelUnpaidOrder
{
    [Reacts<CheckoutExpired>]
    private static Task<Refused?> Handle(CheckoutExpired expired, OrderDesk orders, CancellationToken ct) => orders.CancelAsync(expired.Order, "It was not paid in time.", ct);
}
