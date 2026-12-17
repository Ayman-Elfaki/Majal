# Soft Deletes Guide

Some rows must stay after they are deleted, because history (orders, reservations) still points at them. Majal's
`[SoftDeletable]` attribute hides such entities instead of removing them.

## Usage

```csharp
using Majal;

namespace MyProject.Domain;

[Entity, SoftDeletable]
public sealed partial class Category
{
    public string Name { get; private set; } = string.Empty;
}

category.Delete(clock.GetUtcNow());   // idempotent: a second call keeps the first time
category.Restore();
```

## Generated Code

```csharp
partial class Category : global::Majal.ISoftDeletable
{
    public DateTimeOffset? DeletedAt { get; private set; }
    public bool IsDeleted => DeletedAt is not null;   // not mapped

    public void Delete(DateTimeOffset now);
    public void Restore();
}
```

A single `DeletedAt` column says both whether and when; there is no separate flag to keep in step.

## With EF Core

- **Named query filter.** `SoftDeleteFilterConvention` adds a filter named `MajalQueryFilters.SoftDelete`
  (`"soft-delete"`) that hides rows with a `DeletedAt`. Because it is named, you can lift it alone and keep every other
  filter (a tenant or branch filter, the translation filter):

  ```csharp
  var all = await db.Categories.IgnoreSoftDeleteFilter().ToListAsync(ct);
  // same as
  var all = await db.Categories.IgnoreQueryFilters(MajalQueryFilters.SoftDeleteOnly).ToListAsync(ct);
  ```

- **`Remove` becomes a soft delete.** `MajalSaveChangesInterceptor` turns `db.Categories.Remove(category)` into
  `category.Delete(now)` with the context's clock, and saves the row instead of deleting it.
- **Children are not cascade-deleted.** EF Core marks the children a removed parent holds as deleted. Majal undoes
  that: soft-deletable children are soft-deleted with the parent, and the others are kept, so `Restore()` brings the
  whole aggregate back. A child you removed from the collection yourself is still deleted.
- **Uniqueness.** `SoftDeleteUniqueIndexConvention` automatically gives every unique index on an `ISoftDeletable`
  entity a `"DeletedAt" IS NULL` filter (unless `.IncludeDeleted()` is called on the index), freeing soft-deleted
  values for reuse. `EnsureUniqueAsync` sees soft-deleted rows by default; pass `ignoreQueryFilters: false` to match
  a filtered unique index.

See [EF Core Integration](ef-core.md).
