# DTOs Guide

A **DTO** (Data Transfer Object) is a flat, serialization-friendly shape of a domain type, generated from that type's static factory method. Majal's `[DtoFor<T>]` attribute inspects the factory method's parameters and generates matching DTO properties, so the DTO always stays in sync with how the domain type is actually constructed.

Majal brings compile-time, zero-overhead mapping inspired by Mapster, including forward mapping (`FromEntity`, `FromEntityOrDefault`), queryable expressions (`Projection`), and reverse reconstruction (`ToEntity`).

---

## Quick Start

Mark a partial class or record with `[DtoFor<TSource>]`. `TSource` must expose a static factory method (`Create` by default):

```csharp
using Majal;

namespace MyProject.Domain;

[Entity]
public partial class User
{
    public static User Create(string name, int age) => new() { Name = name, Age = age };

    public string Name { get; init; } = string.Empty;
    public int Age { get; init; }
}

[DtoFor<User>]
public partial record UserDto;
```

---

## Generated Code

The generator produces:
1. One DTO property per factory-method parameter (see [What a Parameter Becomes](#what-a-parameter-becomes)).
2. Compile-time forward mapping:
   - `FromEntity(User source)`: maps a source entity instance to `UserDto`.
   - `FromEntityOrDefault(User? source)`: null-safe mapping returning `UserDto?`.
   - `Projection`: `Expression<Func<User, UserDto>>` for EF Core / LINQ `IQueryable.Select(...)` projections.
3. Reverse mapping:
   - `ToEntity()`: calls `User.Create(...)` using DTO properties.

```csharp
partial record UserDto
{
    public required string Name { get; init; }
    public required int Age { get; init; }

    public static UserDto FromEntity(global::MyProject.Domain.User source) =>
        new()
        {
            Name = source.Name,
            Age = source.Age,
        };

    public static UserDto? FromEntityOrDefault(global::MyProject.Domain.User? source) =>
        source is null ? null : FromEntity(source);

    public static global::System.Linq.Expressions.Expression<global::System.Func<global::MyProject.Domain.User, UserDto>> Projection =>
        source => new UserDto
        {
            Name = source.Name,
            Age = source.Age,
        };

    public global::MyProject.Domain.User ToEntity() =>
        global::MyProject.Domain.User.Create(
            name: this.Name,
            age: this.Age
        );
}
```

Collections become `IReadOnlyList<T>` on the DTO (filled with `ToList()`), whatever the source collection type;
`ToEntity()` converts back to the array, list or set the factory takes.

---

## What a Parameter Becomes

| Factory parameter | DTO property | `ToEntity()` |
|---|---|---|
| Scalar (`string`, `int`, enum, `Guid`, …) | Same type | Passed through |
| Single-value value object (`ValueObject<string>`, one-member `[ValueObject]`) | The wrapped value (`string Email`) | `Email.Create(this.Email)` |
| Composite value object (`Money`) | A nested DTO (`MoneyDto Price`), or inlined with `[DtoFlatten<Money>]` | `this.Price.ToValueObject()` |
| Entity (`OrderLine`) | A nested DTO (`OrderLineDto`) | `this.Line.ToEntity()` |
| Aggregate (`Customer`) | Its id (`Guid CustomerId`, `IReadOnlyList<Guid> TagIds` for collections) | A `ToEntity` parameter |
| Abstract type with derived factories (`Payment`) | A polymorphic nested DTO | Dispatches to the derived DTO |
| Anything else | Left out (MJ102) | A `ToEntity` parameter |

Members other generators add (`Id`, `CreatedAt`, `UpdatedAt`, `DeletedAt`, `IsDeleted`, `SortOrder`, `Locale`, `Value`)
are readable like any other member, so `[DtoInclude]`, `MapFrom` and declared properties can use them.

### `ToEntity` Parameters

When the DTO can't supply a factory argument, `ToEntity` asks for it instead of guessing. That covers aggregates
(loaded from your repository), parameters you `[DtoIgnore]`, parameters the DTO can't carry, and nested DTOs whose own
`ToEntity` needs arguments. The build reports each as info MJ108 so you see the signature change.

```csharp
[Entity, Aggregate]
public partial class Order
{
    public static Order Create(Customer customer, List<OrderLine> lines, DateTimeOffset placedAt) => ...;
}

[DtoFor<Order>]
[DtoIgnore("PlacedAt")]
public partial record PlaceOrderDto;

// Generated: public Order ToEntity(Customer customer, DateTimeOffset placedAt)
var order = dto.ToEntity(await customers.GetAsync(dto.CustomerId, ct), clock.GetUtcNow());
```

---

## Nested DTOs

A member whose type is an entity or a composite value object maps to a nested DTO. The generator picks one in this order:

1. The DTO named with `[DtoMember("Lines", Dto = typeof(LineDto))]`.
2. The single `[DtoFor]` DTO declared for that type that supports the directions the parent needs. If you declare
   several, it reports MJ106 and generates one instead; name the one you want with `Dto`.
3. A DTO it generates, named `{Prefix}{Type}{Suffix}` (`OrderLineDto`).

### Shared nested DTOs (default)

Generated nested DTOs are written **beside** the root DTO (same namespace and containing types) and shared: every root
DTO in that place that needs `OrderLineDto` uses the same type, so `OrderDto.Lines` and `OrderSummaryDto.Lines` are
both `IReadOnlyList<OrderLineDto>`. The shared DTO gets the union of the directions its users need and the widest of
their accessibilities.

Two different types that would get the same name in the same place (`A.Item` and `B.Item` both become `ItemDto`) are
an error (MJ104); the member is left out until you declare one DTO yourself or give one root a `Prefix`.

### Per-root nested DTOs

Set `NestedDtos = NestedDtoMode.PerRoot` (on `[DtoFor]` or `[DtoConfig]`) to generate each root's nested DTOs
**inside** it, prefixed with the root's name, and never reuse declared DTOs:

```csharp
[DtoFor<Order>(NestedDtos = NestedDtoMode.PerRoot)]
public partial record OrderDto;   // OrderDto.Lines is IReadOnlyList<OrderDto.OrderDtoOrderLineDto>
```

### Which configuration reaches nested DTOs

| Configuration | Applies to |
|---|---|
| `[DtoIgnore("Name")]`, `[DtoMember]`, `[DtoInclude]`, declared properties | The DTO it's on (and, for an abstract source, its derived DTOs) |
| `[DtoIgnore("Address.City")]` | The nested DTO generated for `Address` |
| `[DtoFlatten<T>]`, `[DtoIgnoreType<T>]`, `NameMatching`, `Prefix`, `Suffix`, `FactoryMethod` | The DTO and every DTO generated under it |
| `[DtoIgnore]` on a source member | Every DTO of that source |

Configure a nested DTO separately by declaring it with its own `[DtoFor]`.

### Cycles

`FromEntity` and `Projection` inline nested DTOs, so a cycle (`Node.Parent` is a `Node`) can't be mapped. The member
that closes it is reported as error MJ103 and set to `default!`. Break the cycle by leaving the member out with
`[DtoIgnore("Parent")]` (it becomes a `ToEntity` parameter) or carrying its id:

```csharp
[DtoFor<Node>(Directions = MapDirection.ToDto)]
[DtoMember("Parent", AsId = true)]   // Guid? ParentId
public partial record NodeDto;
```

---

## Forward Mapping (`FromEntity` & `Projection`)

### In-Memory Mapping
Use `FromEntity` to map an entity directly to its DTO:

```csharp
User user = await db.Users.FindAsync(id);
UserDto dto = UserDto.FromEntity(user);
```

For potentially null sources, use `FromEntityOrDefault`:
```csharp
UserDto? dto = UserDto.FromEntityOrDefault(user);
```

### Database Projections (EF Core / IQueryable)
Use `Projection` to project SQL queries directly into DTOs without loading entity graphs into memory:

```csharp
List<UserDto> users = await db.Users
    .AsNoTracking()
    .Select(UserDto.Projection)
    .ToListAsync();
```

---

## Reverse Mapping

### Creating Entities (`ToEntity`)
```csharp
User newUser = userDto.ToEntity();
db.Users.Add(newUser);
await db.SaveChangesAsync();
```

---

## Member Configuration (`[DtoMember]`)

Use `[DtoMember]` to customize mapping for specific properties:

```csharp
[DtoFor<Order>]
[DtoMember("Lines", MapFrom = "LineItems")]
[DtoMember("Note", Nullable = true)]
[DtoMember("Status", Using = typeof(StatusDisplayConverter))]
[DtoMember("Lines", Dto = typeof(LineDto))]
[DtoMember("Parent", AsId = true)]
public partial record OrderDto;
```

- **`MapFrom`**: Points to a different source property or nested path (e.g. `"LineItems"`, `"Customer.Address.City"`).
- **`Nullable`**: Forces the generated DTO property to be nullable even if the domain parameter is non-nullable.
- **`Using`**: Specifies a converter type exposing a **static** `Convert` method (`static TDest Convert(TSource value)`). The generated forward mapping calls `Converter.Convert(source.Member)`. Interface-based converters are not supported.
- **`Dto`**: The `[DtoFor]` DTO to use for a nested entity or value object (see [Nested DTOs](#nested-dtos)).
- **`AsId`**: Carries a nested entity as its id (`ParentId`) instead of a nested DTO; use it to break a cycle.

`MapFrom` and `Using` also work on properties you declare yourself on the partial DTO. A `[DtoMember]`, `[DtoIgnore]`
or `[DtoInclude]` name that matches nothing is reported as warning MJ107.

> `MapFrom` and `Using` apply to forward mapping (`FromEntity` / `Projection`) only. `ToEntity()` always reconstructs the entity from the factory-method parameters by name.

---

## String Lengths (`[StringLength]`)

A string member gets `[StringLength(n)]` when the source type declares its length, so model validation and the OpenAPI
schema enforce the same limit as the domain and the database:

- a `const int Max{Member}Length` on the source type or a base type (any accessibility), or
- `[MaxLength(n)]` or `[StringLength(n)]` on the source property of the same name.

```csharp
[Entity]
public partial class Branch
{
    public const int MaxNameLength = 120;
    public string Name { get; private set; } = "";

    public static Branch Create(string name) =>
        new() { Name = Guard.MaxLength(name, MaxNameLength, nameof(Name)) };
}

// BranchDto.Name is generated as:
// [StringLength(120)] public required string Name { get; init; }
```

With EF Core, `DeclaredMaxLengthConvention` maps the same constant to the column length (see
[EF Core](ef-core.md#declared-string-lengths)), so one constant drives all three.

## Expected Version

An edit form reads an aggregate and sends it back later; by then someone else may have saved it. Set
`ExpectedVersion = true` and the DTO of an aggregate carries the version it was read at:

```csharp
[DtoFor<Pricing>(ExpectedVersion = true)]
public partial record PricingForm;

// Generated: partial record PricingForm : global::Majal.IExpectedVersion
//   public uint? ExpectedVersion { get; init; }           // FromEntity/Projection: ExpectedVersion = source.Version

var pricing = await db.Pricings.GetAsync(id, ct);
db.AssertVersion(pricing, form);   // DbUpdateConcurrencyException (409) when it moved on; null skips the check
```

`ToEntity` ignores it. Set it for every DTO with `[assembly: DtoConfig(ExpectedVersion = true)]`; DTOs of types that
are not aggregates never get it. Your own request types can implement `IExpectedVersion` too.

## Required Strings

With `RequiredStrings = true` (on `[DtoFor]`, or for every DTO on `[DtoConfig]`), each non-nullable `string` member
gets `[Required]`, so model validation rejects a blank value before it reaches the domain and the OpenAPI schema marks
the member required. It applies to the DTO and the nested DTOs generated under it. It is off by default because a
factory may accept an empty string.

```csharp
[assembly: DtoConfig(RequiredStrings = true)]

// CustomerDto.Name: [Required] [StringLength(80)] public required string Name { get; init; }
```

## Excluding Properties & Types

### Ignoring Individual Properties (`[DtoIgnore]`)
To drop specific properties from generation. An ignored factory parameter becomes a `ToEntity` parameter, and a
dotted name (`"Address.City"`) drops the member from the nested DTO:

```csharp
[DtoFor<User>]
[DtoIgnore("PasswordHash", "InternalNotes")]
public partial record UserDto;
```

You can also place `[DtoIgnore]` directly on domain entity properties to omit them from every DTO of that type:
```csharp
public class User
{
    [DtoIgnore]
    public string InternalSecret { get; set; }
}
```

### Ignoring Referenced Types (`[DtoIgnoreType<T>]`)
To drop an entire referenced entity or complex type from nested DTO generation:

```csharp
[DtoFor<Product>]
[DtoIgnoreType<ProductTranslation>]
public partial record CatalogProductDto;
```

---

## Including Non-Factory Entity Properties (`[DtoInclude]`)

Domain entities often have properties managed outside of factory parameters—such as primary keys (`Id`), audit timestamps (`CreatedAt`, `UpdatedAt`), and sort order positions (`SortOrder`).

Use `[DtoInclude]` to generate DTO properties and forward mappings for these members without requiring them in reverse `ToEntity()` instantiation:

```csharp
[DtoFor<Order>]
[DtoInclude(nameof(Order.Id), nameof(Order.CreatedAt))]
public partial record OrderSummaryDto;
```

The generator produces:
- DTO properties with matching types (`Guid Id`, `DateTimeOffset CreatedAt`).
- Direct bindings in `FromEntity(...)` (`Id = source.Id`, `CreatedAt = source.CreatedAt`).
- Inline expressions in `Projection` for LINQ / EF Core queries.
- Clean DDD encapsulation: reverse `ToEntity()` continues invoking `Order.Create(...)` without requiring synthetic IDs or timestamps.

---

## Extending Partial DTOs (Property Auto-Binding)

If you define additional properties manually in your partial DTO declaration whose names match entity properties, Majal automatically binds them in `FromEntity(...)` and `Projection`:

```csharp
[DtoFor<User>]
public partial record UserDto
{
    // Automatically mapped from source.CreatedAt in FromEntity(...) and Projection
    public DateTimeOffset CreatedAt { get; init; }
}
```

---

## Flattening Value Objects (`[DtoFlatten<T>]`)

`[DtoFlatten<TValueObject>]` inlines a value object's factory parameters directly onto the parent DTO:

```csharp
[DtoFor<Product>]
[DtoFlatten<Money>]
public partial record ProductDto;
```

Given `Money.Create(decimal amount, string currency)`, the DTO exposes:
- `PriceAmount` (`decimal`)
- `PriceCurrency` (`string`)

Both `FromEntity(...)` and `ToEntity()` handle the flattening and unflattening automatically. Set `IsReversed = true` to prefix the value object's parameter name instead (e.g. `AmountPrice`).

---

## Name Matching Strategies

By default, Majal matches DTO and Entity properties using exact case-sensitive matching (`NameMatchingStrategy.Exact`). You can configure alternative strategies:

```csharp
[DtoFor<Customer>(NameMatching = NameMatchingStrategy.Flexible)]
public partial record CustomerDto;
```

| Strategy | Description |
|---|---|
| `Exact` | Case-sensitive exact property name matching (default). |
| `IgnoreCase` | Case-insensitive matching (`Firstname` matches `FirstName`). |
| `Flexible` | Case-insensitive and ignores underscores (`first_name` matches `FirstName`). Prefixes and suffixes are not stripped. |

---

## Mapping Directions

Control which mapping methods are emitted with `Directions`:

```csharp
// Read-only query DTO: emits only From and Projection
[DtoFor<Order>(Directions = MapDirection.ToDto)]
public partial record OrderQueryDto;

// Command/Input DTO: emits only To
[DtoFor<Order>(Directions = MapDirection.To)]
public partial record CreateOrderCommand;
```

Available directions:
- `MapDirection.TwoWay` (default: emits both `FromEntity`/`Projection` and `ToEntity`)
- `MapDirection.ToDto` (forward only)
- `MapDirection.ToEntity` / `MapDirection.To` (reverse only)
- `MapDirection.None` (only generates DTO contract properties)

---

## Polymorphic DTOs & Projections

If `TSource` is an abstract base class, Majal generates:
1. An abstract base DTO annotated with `System.Text.Json` polymorphism attributes (`[JsonPolymorphic]`, `[JsonDerivedType]`).
2. Derived DTOs for each concrete subclass.
3. A polymorphic `FromEntity(BaseEntity source)` switch method that delegates to the appropriate concrete DTO's `FromEntity`.
4. A polymorphic `Projection` expression (`Expression<Func<TBaseEntity, TBaseDto>>`) that translates directly in EF Core `IQueryable.Select(...)`:

```csharp
[DtoFor<Product>]
public abstract partial record ProductDto;

// In your query handler / endpoint:
var products = await db.Products
    .AsNoTracking()
    .Select(ProductDto.Projection) // EF Core translates type checks into SQL CASE WHEN
    .ToListAsync(ct);
```

Majal emits clean expression trees using inline ternary type tests (`source is ConcreteType ? (BaseDto)new ConcreteDto { ... } : ...`), ensuring EF Core translates them without client-side evaluation.

Derived DTOs are nested inside the base DTO (`ProductDto.BookProductDto`), and properties every derived DTO has move to
the base. The base DTO's `ToEntity()` dispatches to the derived DTO when none of them needs `ToEntity` parameters;
otherwise call the derived DTO's `ToEntity(...)`.

Nested polymorphic navigation properties (such as an `Order` referencing an abstract `PaymentMethod`) map to the same
polymorphic DTO and are projected into matching nested polymorphic initializers. Derived types are found in the
source type's assembly.

---

## Assembly-Level Configuration (`[DtoConfig]`)

Configure project-wide defaults in `AssemblyInfo.cs` or any source file:

```csharp
[assembly: DtoConfig(
    Prefix = "",
    Suffix = "Dto",
    NameMatching = NameMatchingStrategy.Flexible,
    Directions = MapDirection.TwoWay,
    NestedDtos = NestedDtoMode.Shared
)]
```

Per-attribute properties on `[DtoFor<T>]` override assembly defaults.

---

## Diagnostics

| Id | Severity | Meaning |
|---|---|---|
| MJ008 | Error | The `[DtoFor]` type isn't `partial`. |
| MJ101 | Error | The source type has no static factory method (`Create` or `FactoryMethod`). |
| MJ102 | Warning | A factory parameter has a type a DTO can't carry; it's left out and becomes a `ToEntity` parameter. |
| MJ103 | Error | Nested DTOs form a cycle; the closing member is set to `default!`. |
| MJ104 | Error | Two types would generate a nested DTO with the same name in the same place. |
| MJ105 | Error | A DTO property has no source member to read; it's set to `default!`. Use `MapFrom` or `[DtoIgnore]`. |
| MJ106 | Warning | Several declared DTOs fit a nested member; name one with `[DtoMember(Dto = ...)]`. |
| MJ107 | Warning | A `[DtoIgnore]`, `[DtoMember]`, `[DtoInclude]` or `MapFrom` name matches nothing. |
| MJ108 | Info | `ToEntity` takes parameters the DTO can't supply. |

---

## Migration Guide (from the previous DTO generator)

| Before | Now |
|---|---|
| Nested DTOs generated inside each root (`OrderDto.OrderLineDto`) | Shared beside the root (`OrderLineDto`); set `NestedDtos = NestedDtoMode.PerRoot` for the old placement (`OrderDto.OrderDtoOrderLineDto`) |
| Derived DTOs of a nested polymorphic member generated per root | One polymorphic DTO (`PaymentDto` with `PaymentDto.CardPaymentDto`), reused |
| Collection properties typed like the factory parameter (`IEnumerable<T>`, `List<T>`) | `IReadOnlyList<T>` |
| `global::System.String` in generated code | `string` |
| Unknown config names silently ignored | Warning MJ107 |
| `[DtoIgnore]` on the root applied to nested DTOs with the same member name | Only the root; use `"Address.City"` for a nested member |

### From v1.0.0-alpha

| Old API | Redesigned API |
|---|---|

| `[FlattenDtoFor<T>]` | `[DtoFlatten<T>]` |
| `[ExcludeDtoFor<T>]` | `[DtoIgnoreType<T>]` |
| `[ExcludeDtoFor<T>(Properties = ["..."])]` | `[DtoIgnore("...")]` |
| `[DtoForOptions]` | `[DtoConfig]` |
| `[DtoFor<T>(Nullable = ["Prop"])]` | `[DtoMember("Prop", Nullable = true)]` |
| `[DtoFor<T>(Exclude = ["Prop"])]` | `[DtoIgnore("Prop")]` |
| Manual projection expressions | `MyDto.Projection` / `MyDto.FromEntity(entity)` |
