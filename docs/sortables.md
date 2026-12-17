# Sortables Guide

Majal's `[Sortable]` attribute is for entities that people put in order, for example by drag and drop.

## Usage

```csharp
using Majal;

namespace MyProject.Domain;

[Entity, Sortable]
public sealed partial class MenuItem
{
    public string Label { get; private set; } = string.Empty;
}

item.MoveTo(2);
var menu = items.OrderBy(i => i.SortOrder);
```

## Generated Code

```csharp
partial class MenuItem : global::Majal.ISortable
{
    public int SortOrder { get; private set; }

    public void MoveTo(int sortOrder);   // a negative position throws DomainException ("negative")
}
```

## With EF Core: reordering in one statement

`Majal.EntityFrameworkCore` adds `ReorderAsync`, which saves a whole new order without loading the entities. Each id
gets its zero-based position in the list:

```csharp
await db.MenuItems.Where(i => i.MenuId == menuId).ReorderAsync(idsInOrder, ct);
```

It issues `UPDATE ... SET SortOrder = CASE ...` statements through `ExecuteUpdateAsync`, split into batches for long
lists. Rows of the query that the list leaves out then move after the listed ones, keeping their relative order, so
no two rows share a position. The statements bypass interceptors, so invalidate any cached data yourself. Pass `batchSize` to `ReorderAsync(idsInOrder, batchSize: 100, ct)` if you need smaller batches (the default is `1000`).
