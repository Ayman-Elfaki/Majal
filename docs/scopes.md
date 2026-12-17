# Scopes Guide

Many apps show each caller only part of the data: a tenant's rows, a branch's rows, a customer's own records. Majal
turns that into one marked property and a named query filter, so no query can forget it.

## Usage

Mark the property that scopes an entity with `[ScopeKey]`. The class must be `partial`.

```csharp
[Entity]
public sealed partial class Booking
{
    [ScopeKey]
    public Guid BranchId { get; private init; }    // every booking belongs to a branch
}

[Entity]
public sealed partial class Announcement
{
    [ScopeKey]
    public Guid? BranchId { get; private init; }   // null: applies to every branch
}

[Entity]
public sealed partial class Wallet
{
    [ScopeKey(Filtered = false)]                   // checked per query, not filtered globally
    public Guid CustomerId { get; private init; }
}
```

Majal implements `IScoped<TKey>` on each (`ScopeKey` returns the marked property).

## Filtering with EF Core

Have the context implement `IScopedDbContext<TKey>` with a **public** `Scope` property that reads the current
caller's scope:

```csharp
public sealed class AppDbContext(DbContextOptions<AppDbContext> options, IDataScope<Guid> scope)
    : MajalDbContext(options), IScopedDbContext<Guid>
{
    public IDataScope<Guid> Scope { get; } = scope;

    public DbSet<Booking> Bookings => Set<Booking>();
}

// per request, for example from the signed-in staff member's branches:
services.AddScoped<IDataScope<Guid>>(sp => staff.IsHotelWide
    ? DataScope<Guid>.Unrestricted
    : DataScope<Guid>.To(staff.BranchIds));
```

`MajalDbContext` then adds the filter named `MajalQueryFilters.Scope` (`"scope"`) to every entity whose filtered
`[ScopeKey]` has type `TKey` or `TKey?`:

- An **unrestricted** scope sees every row.
- A **restricted** scope sees rows whose key is in `Scope.Keys`.
- A row with a **null** key (an optional key) applies everywhere, so only an unrestricted scope sees it, and only an
  unrestricted caller can change it.

The scope is read on every query, so one model serves every caller.

Writes are checked too. On save, a restricted scope may only add, change or remove rows whose key is in `Scope.Keys`
(for a changed or removed row, both before and after the change). Anything else throws a `ScopeViolationException`
(code `out_of_scope`, usually a 403), even for a row read with `IgnoreQueryFilters(MajalQueryFilters.ScopeOnly)`. Keys marked
`[ScopeKey(Filtered = false)]` are not checked; use `GetOwnedAsync` for those.

Because the filter is named, hotel-wide work can lift it and keep the soft-delete filter:

```csharp
var allBranches = await db.Bookings.IgnoreQueryFilters(MajalQueryFilters.ScopeOnly).ToListAsync(ct);
```

## The scope itself (`[ScopeRoot]`)

The entity that *is* a scope, such as the `Branch` other entities name in their `BranchId`, has no key property to
mark: its own id is its key. Mark the type `[ScopeRoot]`, and a restricted scope sees, changes and deletes only the
branches it holds; only an unrestricted scope adds one.

```csharp
[Entity, ScopeRoot]
public partial class Branch { ... }

[Entity]
public partial class Room
{
    [ScopeKey] public Guid BranchId { get; private set; }
}
```

Before storing ids a caller sent, check they all name rows the caller can see (the query filters apply, so a branch
outside the scope or a soft-deleted one counts as missing):

```csharp
Guard.Against(!await db.Branches.AllVisibleAsync(request.BranchIds, ct), "A branch was not found.", "unknown_branch");
```

`AllVisibleAsync` works on any entity query; duplicates count once and an empty list passes.

## Global rows

Rows with a null key apply everywhere, but the filter shows them only to an unrestricted scope. To show a branch its
own rows together with the global ones (hotel-wide announcements next to the branch's), use `VisibleOrGlobal`:

```csharp
var announcements = await db.Announcements.VisibleOrGlobal(db.Scope).ToListAsync(ct);
```

It lifts only the scope filter, so soft-deleted rows stay hidden. Writes are still checked against the context's
scope, so a restricted caller can read a global row but not change it.

## Owned records

For a key you check per query, such as a customer's own wallet, use `GetOwnedAsync`. Another owner's row looks exactly
like a missing one (a `NotFoundException`), so callers can't probe for other people's ids:

```csharp
var wallet = await db.Wallets.GetOwnedAsync(currentCustomerId, walletId, ct);
```

See also `GetAsync` and `EnsureUniqueAsync` in [EF Core Integration](ef-core.md#query-helpers).
