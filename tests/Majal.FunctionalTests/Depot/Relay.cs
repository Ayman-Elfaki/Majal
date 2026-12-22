namespace Majal.FunctionalTests.Depot;

/// <summary>A workflow with the odd cases: states that share a moment, steps that follow in one commit, and timeouts that go wrong.</summary>
[Workflow, Ignores<RelayPassed>]
public closed partial record Relay
{
    public ShipmentId Id { get; private init; }

    public string Plan { get; private init; }

    public DateTimeOffset? Until { get; private init; }

    [Factory]
    public static Decision<First> Begin(ShipmentId id, string plan, DateTimeOffset? until) => Start.First(id, plan, until);

    [State("first")]
    public sealed partial record First : Relay
    {
        [Timeout(nameof(Until))]
        private Decision<Relay> Pass() => Plan switch
        {
            "stays" => Any(Stay(this)),
            "detour" or "circle" => Any(Become.Between().Raise(new RelayPassed(Id))),
            _ => Any(Become.Second()),
        };

        /// <summary>From no limit to one.</summary>
        [Transition]
        public Decision<First> LimitTo(DateTimeOffset? until) => Stay(this with { Until = until });
    }

    /// <summary>Left again in the commit that brings it here.</summary>
    [State("between", Final = true)]
    public sealed partial record Between : Relay
    {
        [Reacts<RelayPassed>]
        private Decision<Relay> GoOn() => Plan == "circle" ? Any(Become.First()) : Any(Become.Second());
    }

    [State("second")]
    public sealed partial record Second : Relay
    {
        [Timeout(nameof(Until))]
        private Decision<Third> Pass() => Become.Third().Raise(new RelayFinished(Plan));
    }

    [State("third")]
    public sealed partial record Third : Relay;
}

public sealed record RelayPassed(ShipmentId Relay) : IDomainEvent;

public sealed record RelayFinished(string Plan) : IDomainEvent;

[Feature]
public static partial class MindTheFinish
{
    [Reacts<RelayFinished>]
    private static Refused? Handle(RelayFinished finished, Trouble trouble)
    {
        _ = trouble.RunAsync("finish", null!);
        return finished.Plan == "disputed" ? new Refused("disputed", "Not like this.") : null;
    }
}

[Feature]
public static partial class BeginRelay
{
    [Post("/relays"), Public]
    public sealed record Request(ShipmentId Id, string Plan, DateTimeOffset? Until);

    [Handle]
    private static Decision<Relay.First> Handle(Request request) => Relay.Begin(request.Id, request.Plan, request.Until);
}

[Feature]
public static partial class LimitRelay
{
    [Post("/relays/{id}/limit"), Public]
    public sealed record Request(ShipmentId Id, DateTimeOffset? Until);

    [Handle]
    private static Decision<Relay.First> Handle(Request request, [Load] Relay.First relay) => relay.LimitTo(request.Until);
}

[Feature]
public static partial class GetRelay
{
    [Get("/relays/{id}"), Public]
    public sealed record Request(ShipmentId Id);

    public sealed record Response(string State, DateTimeOffset? Deadline, long Version);

    [Handle]
    private static Response? Handle(Request request, IQueryable<RelayRow> relays) => relays.Where(r => r.Id == request.Id).Select(r => new Response(r.State, r.Deadline, r.Version)).FirstOrDefault();
}
