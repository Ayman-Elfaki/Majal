namespace Majal.FunctionalTests.Depot;

[Id]
public readonly partial record struct OnlinePaymentId;

/// <summary>What the gateway knows about a payment.</summary>
public enum GatewayAnswer
{
    Unpaid,
    Paid,
}

/// <summary>
/// The online payment of a real booking system: it asks the gateway after 2, 10 and 30 minutes, in case its message never
/// came, looks a last time once the payment has expired, and gives back what arrives within a week after that.
/// </summary>
[Workflow]
public closed partial record OnlinePayment
{
    private static readonly double[] Checks = [2, 10, 30];

    public OnlinePaymentId Id { get; private init; }

    public DateTimeOffset ExpiresAt { get; private init; }

    [Factory]
    public static Decision<Waiting> Begin(OnlinePaymentId id, DateTimeOffset expiresAt, DateTimeOffset now) => Start.Waiting(id, expiresAt, 0, NextCheck(0, expiresAt, now));

    /// <summary>The next early check, or the last look when the payment expires first.</summary>
    private static DateTimeOffset NextCheck(int done, DateTimeOffset expiresAt, DateTimeOffset now) =>
        done < Checks.Length && now.AddMinutes(Checks[done]) is var next && next < expiresAt ? next : expiresAt.AddMinutes(5);

    /// <summary>An answer can come at any time, so every state says what it means.</summary>
    [Transition]
    public Decision<OnlinePayment> Record(GatewayAnswer answer) => (this, answer) switch
    {
        (Waiting waiting, GatewayAnswer.Paid) => Any(waiting.Pay()),
        (LastLook look, _) => look.Finish(answer),
        (Expired expired, GatewayAnswer.Paid) => Any(expired.GiveBack()),
        (Closed, GatewayAnswer.Paid) => Refuse("payment_closed", "Money came after more than a week."),
        _ => Stay(this),
    };

    [State("waiting")]
    public sealed partial record Waiting : OnlinePayment
    {
        public int Done { get; private init; }

        public DateTimeOffset Next { get; private init; }

        [Timeout(nameof(Next))]
        private Decision<OnlinePayment> Check(TimeProvider clock) => Next > ExpiresAt
            ? Any(Become.LastLook().Raise(new GatewayCheckDue(Id)))
            : Any(Stay(this with { Done = Done + 1, Next = NextCheck(Done + 1, ExpiresAt, clock.GetUtcNow()) }).Raise(new GatewayCheckDue(Id)));

        [Transition]
        public Decision<Paid> Pay() => Become.Paid();
    }

    [State("last_look")]
    public sealed partial record LastLook : OnlinePayment
    {
        [Transition]
        public Decision<OnlinePayment> Finish(GatewayAnswer answer) => answer == GatewayAnswer.Paid ? Any(Become.Paid()) : Any(Become.Expired());

        [Timeout(Minutes = 10)]
        private Decision<Expired> GiveUp() => Become.Expired();
    }

    [State("paid")]
    public sealed partial record Paid : OnlinePayment;

    [State("expired")]
    public sealed partial record Expired : OnlinePayment
    {
        [Transition]
        public Decision<GivenBack> GiveBack() => Become.GivenBack();

        [Timeout(Days = 7)]
        private Decision<Closed> Close() => Become.Closed();
    }

    [State("given_back")]
    public sealed partial record GivenBack : OnlinePayment;

    [State("closed")]
    public sealed partial record Closed : OnlinePayment;
}

public sealed record GatewayCheckDue(OnlinePaymentId Payment) : IDomainEvent;

[Feature]
public static partial class BeginPayment
{
    [Post("/online-payments"), Public]
    public sealed record Request(OnlinePaymentId Payment, int Minutes);

    [Handle]
    private static Decision<OnlinePayment.Waiting> Handle(Request request, TimeProvider clock) =>
        OnlinePayment.Begin(request.Payment, clock.GetUtcNow().AddMinutes(request.Minutes), clock.GetUtcNow());
}

[Feature]
public static partial class GetOnlinePayment
{
    [Get("/online-payments/{payment}"), Public]
    public sealed record Request(OnlinePaymentId Payment);

    public sealed record Response(string State, DateTimeOffset? Deadline);

    [Handle]
    private static Response? Handle(Request request, IQueryable<OnlinePaymentRow> payments) =>
        payments.Where(p => p.Id == request.Payment).Select(p => new Response(p.State, p.Deadline)).FirstOrDefault();
}

/// <summary>Only asks: by the time the answer is there, the payment may be in another state.</summary>
[Feature]
public static partial class AskGateway
{
    [On<GatewayCheckDue>]
    private static async Task Handle(GatewayCheckDue due, IJobs jobs, Trouble trouble, IServiceProvider services)
    {
        await trouble.RunAsync("ask gateway", services);
        if (trouble.Gateway is { } answer) jobs.Enqueue(new RecordAnswer.Input(due.Payment, answer));
    }
}

[Feature]
public static partial class RecordAnswer
{
    [Job]
    public sealed partial record Input(OnlinePaymentId Payment, GatewayAnswer Answer);

    [Handle]
    private static Decision<OnlinePayment> Handle(Input input, [Load] OnlinePayment payment) => payment.Record(input.Answer);
}

/// <summary>The gateway's own message.</summary>
[Feature]
public static partial class HearFromGateway
{
    [Post("/online-payments/{payment}/paid"), Public]
    public sealed record Request(OnlinePaymentId Payment);

    [Handle]
    private static Decision<OnlinePayment> Handle(Request request, [Load] OnlinePayment payment) => payment.Record(GatewayAnswer.Paid);
}
