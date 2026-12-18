# Auditables Guide

Majal's `[Auditable]` attribute adds creation and modification timestamps that the persistence layer maintains.
Callers never set them.

## Usage

```csharp
using Majal;

namespace MyProject.Domain;

[Entity, Auditable]
public sealed partial class Invoice;
```

## Generated Code

```csharp
partial class Invoice : global::Majal.IAuditable
{
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    void IAuditable.StampCreated(DateTimeOffset now);   // sets both
    void IAuditable.StampUpdated(DateTimeOffset now);   // sets UpdatedAt
}
```

`UpdatedAt` equals `CreatedAt` until the first change, so it is never null and "recently changed" lists sort without
special cases. The stamp methods are explicit interface members, so they are out of the way of domain code.

## With EF Core

`MajalSaveChangesInterceptor` stamps added and modified entities on every save, with the time read once per save from
the context's `TimeProvider`. Override `MajalDbContext.TimeProvider` to control the clock in tests:

```csharp
public sealed class AppDbContext(DbContextOptions<AppDbContext> options, TimeProvider clock)
    : MajalDbContext(options)
{
    // Optional: TimeProvider is auto-resolved from DI when registered.
    protected override TimeProvider TimeProvider => clock;
}
```

An aggregate that called `Touch()` gets a new `UpdatedAt` even when only its children changed. See
[Aggregates](aggregates.md) and [EF Core Integration](ef-core.md).
