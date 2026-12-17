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
- `Log(at, event, Actor<TId> actor, note = null)`, the same with an actor that keeps its id (below);
- the `ITimelined` interface.

A `TimelineEntry` holds `At`, `Event`, `Note`, `Actor`, `ActorId` and `IsSystem`. The event name is required (a blank one throws a
`DomainException` with code `required`); keep it a stable name such as `confirmed` and translate it in the front end.
Entries compare by value.

`Log` takes the time as an argument rather than reading a clock, so tests and the persistence layer agree on it. Pass
the same `now` the command uses.

## Actors

A name alone stops matching once the user renames themselves. Pass an `Actor<TId>` and the entry keeps the id (as
text) beside the name, and marks steps the system took:

```csharp
public void Confirm(DateTimeOffset now, Actor<Guid> by) => Log(now, "confirmed", by);
public void Expire(DateTimeOffset now) => Log(now, "expired", Actor<Guid>.SystemAs("expiry-job"));

reservation.Confirm(now, Actor<Guid>.Of(user.Name, user.Id));
```

`Actor<TId>.Of(name, id?)` is a person or service (a blank name throws `required`), `Actor<TId>.System` is the
system named `system`, and `SystemAs(name)` names the job. Actors compare by value. Entries stored before actor ids
read with `ActorId = null` and `IsSystem = false`.

## With EF Core

`MajalDbContext` stores the timeline as one JSON text column (System.Text.Json's web defaults), so no table or
migration per entity is needed. Each `Log` replaces the list, so EF Core always sees the change. On PostgreSQL you
can store it as `jsonb`:

```csharp
modelBuilder.Entity<Reservation>().Property(r => r.Timeline).HasColumnType("jsonb");
```

The column holds the whole history, so keep timelines to lifecycle steps (tens of entries), not to every edit. For an
audit trail of every change, use a separate table.
