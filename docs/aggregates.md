# Aggregates Guide

An **aggregate** is a cluster of domain objects that changes as one unit. Outside code holds a reference only to its
**root**, and the root raises **domain events** that the rest of the system reacts to once the change is saved.

Majal's `[Aggregate]` attribute generates that infrastructure on an `[Entity]`: a queue of domain events, a way to
mark the root changed when only a child changed, and an optimistic concurrency `Version`.

## Usage

Mark the root with `[Entity]` and `[Aggregate]`. The class must be `partial`. Events implement `IDomainEvent`, a
marker interface; keep them plain, serializable records so an outbox can store them.

```csharp
using Majal;

namespace MyProject.Domain;

public sealed record CartOpened(Guid CartId) : IDomainEvent;
public sealed record ItemAdded(Guid CartId, string Product) : IDomainEvent;

[Entity, Aggregate, Auditable]
public sealed partial class Cart
{
    private readonly List<CartLine> _lines = [];

    public IReadOnlyList<CartLine> Lines => _lines;

    public static Cart Open()
    {
        var cart = new Cart();
        cart.Raise(new CartOpened(cart.Id));
        return cart;
    }

    public void Add(string product)
    {
        _lines.Add(CartLine.For(product));
        Touch();                              // the root changes too, though none of its columns did
        Raise(new ItemAdded(Id, product));
    }
}
```

To publish the events after saving, dequeue them:

```csharp
db.Carts.Add(cart);
await db.SaveChangesAsync(ct);

foreach (var domainEvent in cart.DequeueDomainEvents())
    await bus.PublishAsync(domainEvent);
```

`[Aggregate]` raises `IDomainEvent`. Use `[Aggregate<TEvent>]` for a narrower event type per aggregate, or set a
project-wide default with `[assembly: AggregateOptions(DefaultDomainEventType = typeof(MyEvent))]`.

## Generated Code

```csharp
public partial class Cart : global::Majal.IAggregate<global::Majal.IDomainEvent>
{
    public uint Version { get; private set; }

    public IReadOnlyCollection<IDomainEvent> DomainEvents { get; }
    public IReadOnlyList<IDomainEvent> DequeueDomainEvents();   // returns and clears the queue
    public bool ConsumeTouched();                               // read and reset by the EF Core interceptor

    protected void Raise(IDomainEvent domainEvent);
    protected void Touch();
}
```

`Raise` and `Touch` are `protected`: only the aggregate decides what happened to it.

## With EF Core

With `Majal.EntityFrameworkCore` and `MajalDbContext<TLocale>`:

- `Version` is a concurrency token. Saving increments it, and a save based on a stale copy throws
  `DbUpdateConcurrencyException`. On PostgreSQL you can map it to `xmin` instead.
- A root that called `Touch()` is saved even if only its children changed, so its `UpdatedAt` and `Version` move.
- `DomainEvents` is not mapped.

See [EF Core Integration](ef-core.md).
