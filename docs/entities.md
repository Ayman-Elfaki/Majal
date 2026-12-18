# Entities Guide

An **entity** is defined by its identity rather than its attributes: two entities with the same values are still
different if their ids differ.

Majal's `[Entity]` attribute generates the id and the identity-based equality.

## Usage

Mark the class with `[Entity]`. The class must be `partial`, and so must any type it is nested in (MJ008 otherwise).
The generated part declares no access modifier, so the class is as accessible as you declare it; records aren't
supported (MJ009), because they already define the equality an entity generates.

```csharp
using Majal;

namespace MyProject.Domain;

[Entity]
public sealed partial class Product
{
    public string Name { get; private set; } = string.Empty;

    public static Product Create(string name) => new() { Name = name };
}
```

## Ids

By default the id is a `Guid` assigned when the entity is created, time-ordered (UUID v7, through
`Guid.CreateVersion7()` on .NET 9 and later, `Guid.NewGuid()` before that). Time-ordered ids index well, sort in
creation order, and work as a tie breaker for keyset pagination. Because the id exists before the first save, you can
raise events and build references with it straight away.

The `Id` setter is `protected init` (`private init` on a sealed class): an id is set once, by the entity itself.

Other id types:

```csharp
[Entity<int>]          // left to the database (identity column)
public partial class LegacyOrder;

[assembly: EntityOptions(DefaultIdType = typeof(long))]   // changes what [Entity] means project-wide
```

Declare `Id` yourself and Majal keeps yours.

## Generated Code

```csharp
partial class Product : IEntity<Guid>, IComparable, IComparable<Product>
{
    private Product() { }   // protected on a class that is not sealed, unless you declare a constructor

    public Guid Id { get; private init; } = Guid.CreateVersion7();

    public override bool Equals(object? obj);   // same runtime type and same id
    public static bool operator ==(Product? a, Product? b);
    public static bool operator !=(Product? a, Product? b);
    public override int GetHashCode();          // from the type and the id
    public int CompareTo(Product? other);       // by id
}
```

A type that declares any constructor of its own gets no generated one. An entity that is only ever built in one
place with an object initializer, such as an append-only log row, can declare `public SignInAttempt() { }` and use
`init` properties: `new SignInAttempt { Email = email, Outcome = outcome }`. MJ018 reports the public constructor as
information; suppress it for that type.

Two entities are equal when they have the same runtime type and the same id. A transient entity (one whose id is
still the default, such as an `int` id before the first save) is equal only to itself.

## Encapsulation

An entity is in charge of its own state. Three analyzers suggest it (both `Info` by default):

| Rule | Reports | Instead |
| --- | --- | --- |
| MJ017 | A public `set` or `init` accessor on an `[Entity]` or `[Aggregate]` (or a type derived from one) | A method that keeps the rules, with a `private set`. The code fix makes the accessor private. |
| MJ018 | A public constructor (or primary constructor) on a concrete entity | A static factory (`Create`) that validates its input, and a private constructor for EF Core. |
| MJ021 | A navigation (or collection) from an entity or aggregate to another aggregate root | Its id, marked `[References<T>]` (see [Aggregates](aggregates.md#referencing-other-aggregates)). |

A setter an interface requires, a static property, a `required` member (no code fix) and the constructors of an
abstract entity are left alone. To enforce the rules, raise them in `.editorconfig`:

```ini
[*.cs]
dotnet_diagnostic.MJ017.severity = warning
dotnet_diagnostic.MJ018.severity = warning
dotnet_diagnostic.MJ021.severity = warning
```

## Foreign keys

For each navigation to another entity, Majal adds the foreign key property (`Customer` → `CustomerId`) with the
target's id type, unless you declare it. Turn this off with `[Entity(GenerateForeignKeys = false)]` or
`[assembly: EntityOptions(GenerateForeignKeys = false)]`.

## Collections (`[Encapsulated]`)

A collection only its entity may change needs a private list and a read-only view of it. Declare the view as a partial,
get-only property and Majal writes the rest:

```csharp
[Entity, Aggregate]
public sealed partial class Pricing
{
    [Encapsulated] public partial IReadOnlyList<PricingTier> Tiers { get; }
    [Encapsulated] public partial IReadOnlyList<Guid> RoomIds { get; }

    public void AddTier(PricingTier tier) => _tiers.Add(tier);   // the generated backing list
}

// Generated:
// private global::System.Collections.Generic.List<PricingTier> _tiers = new();
// public partial global::System.Collections.Generic.IReadOnlyList<PricingTier> Tiers => _tiers;
```

`IReadOnlyList<T>`, `IReadOnlyCollection<T>` and `IEnumerable<T>` are backed by a `List<T>`, `IReadOnlySet<T>` by a
`HashSet<T>`; the field is the property's name in `_camelCase`. The property must be an instance `partial` property
with only `get;` (C# 13 or later); anything else is reported as MJ020. With EF Core the collection is mapped through
the field with no configuration (see [EF Core](ef-core.md#collections-encapsulated)).

## References to other aggregates

Aggregates point at each other by id, without navigations. Mark such an id (or a list of ids) with `[References<T>]`:

```csharp
[Entity, Aggregate]
public sealed partial class Pricing
{
    [References<Branch>] public Guid? BranchId { get; private set; }
    [References<Room>, Encapsulated] public partial IReadOnlyList<Guid> RoomIds { get; }
}
```

With EF Core, a single id is indexed (`Indexed = false` turns that off) without a foreign key constraint, so the target
can live in another module or schema, and `db.EnsureReferencesExistAsync(pricing, ct)` checks every marked id in one
call (see [EF Core](ef-core.md#references-to-other-aggregates)). `[References(typeof(Branch))]` is the non-generic form.

## With EF Core

`MajalModelConvention` marks a `Guid` key as never generated by the database, so EF Core inserts (rather than
updates) a new child it reaches through a navigation. See [EF Core Integration](ef-core.md).
