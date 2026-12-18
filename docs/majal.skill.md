# AI Skill: Majal Coding Assistant

This skill enables an AI agent to effectively use and maintain the Majal library. Majal is a Roslyn-based source generator library for implementing Domain-Driven Design (DDD) patterns.

## Core Capabilities

### 1. Entity and Aggregate Generation
Use `[Entity]` and `[Aggregate]` attributes to define domain models (`[Aggregate]` implies `[Entity]`, so omit `[Entity]` unless customizing `TId` with `[Entity<TId>]`).
- **Rules**: Classes MUST be `partial`.
- **Generation**: Adds a UUID v7 `Guid` `Id` (`protected init`, assigned on creation) and equality by type and id.
  `[Entity<int>]` or `EntityOptions(DefaultIdType = ...)` choose another id type.
- **Aggregates**: raise `IDomainEvent` records through the protected `Raise(...)`; call the protected `Touch()` when only
  a child changed; callers publish `DequeueDomainEvents()` after saving. `Version` is the concurrency token.

```csharp
public sealed record ProductRenamed(Guid ProductId) : IDomainEvent;

[Aggregate]
public sealed partial class Product
{
    public string Name { get; private set; } = string.Empty;

    public void Rename(string name)
    {
        Name = name;
        Raise(new ProductRenamed(Id));
    }
}
```

### 2. Value Object Generation
- **Simple (Generic)**: Use `[ValueObject<T>]` for single-value wrappers (primitives or enums). Generates `Value` property and conversion operators. For enum types, also generates `static readonly` fields for each enum member (e.g., `Status.Pending`).
- **Complex (Non-Generic)**: Use `[ValueObject]` for multi-property objects (e.g., `Money`). 
- **Rules**: Classes or Structs MUST be `partial` (records are not supported — `MJ009`).
- **User Implementation**: For non-generic VOs, implement a `static Create(...)` factory method and `private IEnumerable<object?> GetEqualityComponents()` (or `IEnumerable<object?>` components).

```csharp
[ValueObject<string>]
public readonly partial struct ProjectName;

[ValueObject<OrderStatus>]
public readonly partial struct Status;
// Generated: Status.Pending, Status.Shipped, Status.Delivered, etc.

[ValueObject]
public readonly partial struct Money
{
    public required decimal Amount { get; init; }
    public required string Currency { get; init; }

    public static Money Create(decimal amount, string currency) => new() { Amount = amount, Currency = currency };

    private IEnumerable<object?> GetEqualityComponents()
    {
        yield return Amount;
        yield return Currency;
    }
}
```

### 3. Auditing and Soft Deletion
- `[Auditable]`: Adds `CreatedAt` and `UpdatedAt` (private setters). The EF Core interceptor stamps them on save from the
  context's `TimeProvider`; never set them by hand.
- `[SoftDeletable]`: Adds `DeletedAt`, `IsDeleted`, `Delete(now)` and `Restore()`. A named `soft-delete` query filter
  hides deleted rows; `IncludeDeleted()` / `OnlyDeleted()` lift only that filter.

### 4. Multi-language Support
Use `[Translatable<TLocale>]` (usually `TLocale` is `CultureInfo` or `string`) for translation rows.
- **Generation**: Adds a `Locale` property of type `TLocale`.
- With `[assembly: TranslatableOptions("en", "ar")]`, Majal also generates `LocalizedText` (required) and `Localized<T>`
  (`Localized<string?>` for optional text) records (`En`, `Ar`, `In(locale)`) for text stored inline on the entity. EF Core stores them as JSON columns with no
  configuration.

### 5. Sorting
- `[Sortable]`: Adds `int SortOrder` and `MoveTo(int)`. `ReorderAsync(idsInOrder)` saves a new order in one statement.

### 6. Scopes and Domain Errors
- `[ScopeKey]` on a `BranchId`/`TenantId`/`CustomerId` property scopes an entity. A context implementing
  `IScopedDbContext<TKey>` filters it to `Scope.Keys` (named `scope` filter); `[ScopeKey(Filtered = false)]` plus
  `GetOwnedAsync(owner, id)` / `TryGetOwnedAsync(owner, id)` for per-query ownership. `VisibleOrGlobal(db.Scope)` reads a scope's rows plus the
  global (null-key) ones.
- Enforce rules with `Guard.*` (throws `DomainException` with a code); use `NotFoundException.For<T>(id)`,
  `ConflictException` and `ForbiddenException`. Prefer `GetAsync(id)` and `EnsureUniqueAsync(...)` over hand-written
  lookups, and `LikePattern.Contains(term)` with `EF.Functions.Like(..., LikePattern.Escape)` for searches.
- Name filters when lifting them: `IncludeDeleted()`, `OnlyDeleted()`, `AllScopes()`, `AllLocales()`, or `IgnoreMajalFilters()`, never `IgnoreQueryFilters()`
  (analyzer `MJ013`).
- Status enums: `[StateMachine]` on the enum and `[TransitionsTo(...)]` on members, then
  `Status = Status.TransitionTo(target)` in the aggregate. Lifecycle history: `[Timeline]` and `Log(now, "event")`.

### 7. Reactions, Caching and Paging
- `IDomainEventReaction<TEvent, TContext>` (scoped service) runs inside the save that raised the event and is handed
  the saving context; its changes commit with the command and a throw aborts it. Prefer it to `IDomainEventReaction<TEvent>`
  (no context parameter) whenever the reaction changes data. Register them all with the generated `services.AddMajal(majal => majal.Add<Assembly>())`.
  Publish events after the commit for anything else, with `db.AfterCommit(ct => ...)`.
- An edit that sends back the `Version` it read calls `db.AssertVersion(aggregate, version)` before changing it.
- Collections an entity owns: `[Encapsulated] public partial IReadOnlyList<T> Items { get; }`, changed through the
  generated `_items` list; EF Core maps it with no configuration.
- Ids of other aggregates: `[References<Branch>] public Guid BranchId`; indexed, checked with
  `db.EnsureReferencesExistAsync(entity, ct)`, and shown with `db.Branches.LookupAsync(ids, b => b.Name)`.
- Table names: `[assembly: TableNaming]` (snake_case plural) and `[assembly: DatabaseSchema("billing", Namespace = "App.Billing")]`
  instead of `ToTable(...)`. Scope keys, references and `(SortOrder, Id)` are indexed by convention.
- Store a list or object as one JSON column with `.HasJsonConversion()`.
- `[Cached("tag")]` on an entity plus one `ICacheInvalidator` service invalidates those tags after the commit.
- `ToKeysetPageAsync(new KeysetRequest(after, before, size), order => order.Descending(...), e => new Row(...), ct)`
  for paging; pass `page.EndCursor`/`StartCursor` back as `After`/`Before`. Keys must be non-null (`?? fallback`).
  `Last: true` gives the last page and `IncludeTotal: true` fills `TotalCount`.
- Reactions never call `SaveChanges`. A restricted scope cannot write outside it (`ScopeViolationException`). `Localized<T>` holds non-text values per locale.

## Interaction Guidelines for AI

1.  **Always use `partial`**: When creating or modifying classes/records marked with Majal attributes, ensure they have the `partial` keyword.
2.  **Refer to Samples**: Look at `samples/EShop` for idiomatic usage.
3.  **Check Generated Code**: Remember that many properties (`Id`, `CreatedAt`, `Locale`, etc.) are NOT visible in the source file but are available at compile-time and via IntelliSense.
4.  **EF Core Integration**: 
    - Enable by adding `<PackageReference Include="Majal.EntityFrameworkCore" />` alongside `Majal` in the `.csproj` (no MSBuild property needed — the package reference itself is the opt-in).
    - Prefer inheriting from `MajalDbContext<TLocale>` so conventions and interceptors are registered automatically via `UseMajal(...)` and `AddMajalInterceptors()`.
    - If you need custom conversions or extra conventions, call `base.ConfigureConventions(builder)` and add your custom configuration afterward.
    - Turn single conventions off in `ConfigureMajal(MajalConventionOptions options)` (`options.Conventions &= ~MajalConventions.EnumsAsNames`). A plain `DbContext` picks them with `configurationBuilder.UseMajal(this, majal => ...)`; options set jsonb collections (`majal.Collections`), the app's own indexed interfaces (`majal.Indexes.Index<T>(...)`) and irregular plurals (`majal.Tables.Pluralize`).
    - A missing reference throws the context's own exception when it implements `IMissingReferenceErrors`.
    - Refer to `docs/ef-core.md` for full details.

## Common Patterns

### Creating a complete Aggregate
```csharp
[Aggregate]
[Auditable, SoftDeletable]
public sealed partial class Order
{
    public Guid CustomerId { get; private init; }

    public static Order Place(Guid customerId)
    {
        var order = new Order { CustomerId = customerId };
        order.Raise(new OrderPlaced(order.Id));
        return order;
    }
    // Id, CreatedAt, UpdatedAt, DeletedAt and Version are generated
}
```

### Defining a Translatable Entity
```csharp
[Entity]
[Translatable<string>]
public partial class CategoryTranslation
{
    public required string Name { get; set; }
    // Locale is generated
}
```
