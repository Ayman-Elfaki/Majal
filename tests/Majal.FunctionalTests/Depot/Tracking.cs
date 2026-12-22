namespace Majal.FunctionalTests.Depot;

[Id]
public readonly partial record struct ShipmentId;

/// <summary>What the workflow below is about.</summary>
[Aggregate]
public closed partial record Shipment
{
    public ShipmentId Id { get; private init; }

    [Factory]
    public static Decision<Booked> Book(ShipmentId id, string plan) => Start.Booked(id).Raise(new ShipmentBooked(id, plan));

    [State("booked")]
    public sealed partial record Booked : Shipment
    {
        [Transition]
        public Decision<Done> Arrive() => Become.Done().Raise(new ShipmentArrived(Id));

        [Transition]
        public Decision<Booked> BookAgain() => Stay(this).Raise(new ShipmentBooked(Id, "slow"));

        [Transition]
        public Decision<CalledOff> CallOff() => Become.CalledOff().Raise(new ShipmentCalledOff(Id));
    }

    [State("done")]
    public sealed partial record Done : Shipment;

    [State("called_off")]
    public sealed partial record CalledOff : Shipment;
}

public sealed record ShipmentBooked(ShipmentId Shipment, string Plan) : IDomainEvent;

public sealed record ShipmentArrived(ShipmentId Shipment) : IDomainEvent;

public sealed record ShipmentCalledOff(ShipmentId Shipment) : IDomainEvent;

/// <summary>Something the workflow wants others to do.</summary>
public sealed record TrackingNoted(string Text) : IDomainEvent;

/// <summary>Looks after a shipment until it arrives: it checks at certain moments, then reminds in an interval, then gives up.</summary>
[Workflow]
public closed partial record Tracking
{
    public ShipmentId Id { get; private init; }

    public string Plan { get; private init; }

    [Reacts<ShipmentBooked>]
    private static Decision<Moving>? Begin(ShipmentBooked booked, TimeProvider clock)
    {
        if (booked.Plan == "untracked") return null;
        return Start.Moving(booked.Shipment, booked.Plan, 0, clock.GetUtcNow().AddMilliseconds(booked.Plan == "slow" ? 60_000 : 300));
    }

    [State("moving")]
    public sealed partial record Moving : Tracking
    {
        public int Checks { get; private init; }

        public DateTimeOffset NextCheck { get; private init; }

        [Timeout(nameof(NextCheck))]
        private Decision<Tracking> Check(TimeProvider clock) => Checks < 2
            ? Any(Stay(this with { Checks = Checks + 1, NextCheck = clock.GetUtcNow().AddMilliseconds(300) }).Raise(new TrackingNoted($"check {Checks + 1}")))
            : Any(Become.Overdue(0));

        [On<ShipmentArrived>]
        private Decision<Arrived> Arrive() => Become.Arrived();

        [Reacts<ShipmentCalledOff>]
        private Decision<Stopped> Stop() => Become.Stopped();
    }

    [State("overdue")]
    public sealed partial record Overdue : Tracking
    {
        public int Reminders { get; private init; }

        [Timeout(Seconds = 0.4)]
        private Decision<Tracking> Remind(IJobs jobs)
        {
            if (Reminders == 2) return Plan == "hopeless" ? Refuse("hopeless", "It cannot be lost either.") : Any(Become.Lost());
            jobs.Enqueue(new WriteNote.Input($"reminder {Reminders + 1}"));
            return Any(Stay(this with { Reminders = Reminders + 1 }));
        }

        [On<ShipmentArrived>]
        private Decision<Arrived> Arrive() => Become.Arrived();

        [Reacts<ShipmentCalledOff>]
        private Decision<Stopped> Stop() => Become.Stopped();
    }

    [State("arrived"), Ignores<ShipmentArrived>, Ignores<ShipmentCalledOff>]
    public sealed partial record Arrived : Tracking;

    [State("stopped"), Ignores<ShipmentArrived>, Ignores<ShipmentCalledOff>]
    public sealed partial record Stopped : Tracking;

    /// <summary>What is lost may still turn up.</summary>
    [State("lost", Final = true), Ignores<ShipmentCalledOff>]
    public sealed partial record Lost : Tracking
    {
        [On<ShipmentArrived>]
        private Decision<Arrived> Arrive() => Become.Arrived().Raise(new TrackingNoted("turned up"));
    }
}

[Feature]
public static partial class NoteTracking
{
    [On<TrackingNoted>]
    private static async Task<Decision<Note>> Handle(TrackingNoted noted, Trouble trouble, IServiceProvider services)
    {
        await trouble.RunAsync(noted.Text, services);
        return Note.Write(noted.Text);
    }
}

[Feature]
public static partial class BookShipment
{
    [Post("/shipments"), Public]
    public sealed record Request(ShipmentId Shipment, string Plan, bool Refuse = false);

    [Handle]
    private static async Task<Decision<Shipment.Booked>> Handle(Request request, Trouble trouble, IServiceProvider services)
    {
        await trouble.RunAsync($"book {request.Plan}", services);
        return request.Refuse ? new Refused("no", "Not today.") : Shipment.Book(request.Shipment, request.Plan);
    }
}

/// <summary>Raises the event that starts the workflow once more, for a shipment that has one.</summary>
[Feature]
public static partial class BookAgain
{
    [Post("/shipments/{shipment}/again"), Public]
    public sealed record Request(ShipmentId Shipment);

    [Handle]
    private static Decision<Shipment.Booked> Handle(Request request, [Load] Shipment.Booked shipment) =>
        shipment.BookAgain();
}

[Feature]
public static partial class ArriveShipment
{
    [Post("/shipments/{shipment}/arrive"), Public]
    public sealed record Request(ShipmentId Shipment);

    [Handle]
    private static Decision<Shipment.Done> Handle(Request request, [Load] Shipment.Booked shipment) => shipment.Arrive();
}

[Feature]
public static partial class CallOffShipment
{
    [Post("/shipments/{shipment}/call-off"), Public]
    public sealed record Request(ShipmentId Shipment);

    [Handle]
    private static async Task<Decision<Shipment.CalledOff>> Handle(Request request, [Load] Shipment.Booked shipment, Trouble trouble, IServiceProvider services)
    {
        await trouble.RunAsync("call off", services);
        return shipment.CallOff();
    }
}
