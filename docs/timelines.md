# Timelines Guide

A booking, request or recording often needs its history on screen: when it was made, confirmed, rescheduled or
canceled, by whom, and why. `[Timeline]` gives an entity an append-only list of those steps, stored in one column.

## Usage

```csharp
[Entity, Aggregate, Timeline]
public sealed partial class Reservation
{
    public ReservationStatus Status { get; private set; }

    public void Confirm(DateTimeOffset now, string staff)
    {
        Status = Status.TransitionTo(ReservationStatus.Confirmed);
        Log(now, "confirmed", actor: staff);
    }

    public void Cancel(DateTimeOffset now, string reason, string? staff)
    {
        Status = Status.TransitionTo(ReservationStatus.Canceled);
        Log(now, "canceled", reason, staff);
    }
}
```

Majal generates:

- `IReadOnlyList<TimelineEntry> Timeline`, oldest step first, empty for a new entity;
- `Log(at, event, note = null, actor = null)`, `protected` (`private` on a sealed class), which appends a step;
- the `ITimelined` interface.

A `TimelineEntry` holds `At`, `Event`, `Note` and `Actor`. The event name is required (a blank one throws a
`DomainException` with code `required`); keep it a stable name such as `confirmed` and translate it in the front end.
Entries compare by value.

`Log` takes the time as an argument rather than reading a clock, so tests and the persistence layer agree on it. Pass
the same `now` the command uses.

## With EF Core

`MajalDbContext` stores the timeline as one JSON text column (System.Text.Json's web defaults), so no table or
migration per entity is needed. Each `Log` replaces the list, so EF Core always sees the change. On PostgreSQL you
can store it as `jsonb`:

```csharp
modelBuilder.Entity<Reservation>().Property(r => r.Timeline).HasColumnType("jsonb");
```

The column holds the whole history, so keep timelines to lifecycle steps (tens of entries), not to every edit. For an
audit trail of every change, use a separate table.
