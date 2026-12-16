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

### Reacting in the same save

Implement `IDomainEventReaction<TEvent>` for a follow-up that must happen in the same database transaction as the
command, such as reserving stock when an order is placed:

```csharp
public sealed class ReserveStock(AppDbContext db) : IDomainEventReaction<OrderPlaced>
{
    public async Task ReactAsync(OrderPlaced placed, CancellationToken ct)
    {
        var item = await db.Stock.SingleAsync(s => s.Product == placed.Product, ct);
        item.Take(placed.Quantity); // throws DomainException when there is not enough
    }
}

builder.Services.AddScoped<IDomainEventReaction<OrderPlaced>, ReserveStock>();
```

- Reactions run before the save writes anything, and their changes are saved with the command's. A reaction that
  throws aborts the save.
- Each reaction handles an event once, even across several saves. When one throws, the next save of the same context
  runs that reaction again, but not the ones that already succeeded. Events a reaction raises get their own reactions
  in the same save, up to `MajalDomainEventInterceptor.MaxReactionPasses` rounds.
- A reaction must not call `SaveChanges`: its changes are saved with the command's, and a save from inside a reaction
  throws `InvalidOperationException` (otherwise it would commit half the command).
- Reactions are resolved from the context's services; see
  [EF Core Integration](ef-core.md#domain-event-reactions-majaldomaineventinterceptor) for pooled and hand-made contexts.
- Events stay on the aggregate, so you can still `DequeueDomainEvents()` after the commit and publish them for work
  that calls other services or may run later.
- Events must be reference types (records or classes), which `IDomainEvent` records are.

See [EF Core Integration](ef-core.md).
