# Changelog

## Unreleased

### Added

- **C# 15 unions (.NET 11).** `UnionConvention` (`MajalConventions.Unions`, on by default) stores a union-typed property
  as one JSON column tagged with its case, `{"$case":"CreditCardPayment","value":{...}}`; `options.Unions` sets the
  column type and serializer options. `MajalUnionJsonConverterFactory` gives APIs the same tagged form.
- **Errors as values (.NET 11).** `Outcome<T>`, a union of the result, a `DomainError` and a `NotFoundError`, with
  `Outcome.Try`/`TryAsync`, `GetValueOrThrow()` and `TryGetAsync(id)`. `Majal` now also ships `lib/net11.0`.
- **EShop on .NET 11.** The sample's payment method is a union stored on the order (no payment table any more), and
  `GET /orders/{id}` switches on an `Outcome<Order>`.

- **EF Core 11.** `Majal.EntityFrameworkCore` ships its runtime for EF Core 10 (`lib/net10.0`) and EF Core 11
  (`lib/net11.0`). Before, a project on EF Core 11 failed to build its model as soon as an entity had a
  `[References<T>]` id (`MissingMethodException` for `IConventionIndex.get_Properties()`).
- **Choosing conventions.** `MajalConventionOptions` turns single conventions off (`MajalConventions`) and sets their
  options, through `MajalDbContext.ConfigureMajal` or `UseMajal(this, configure)` on any `DbContext`.
- **Collections as jsonb.** `options.Collections` sets the JSON column type, the serializer options, and whether lists
  of primitives are stored as JSON too.
- **Indexes for your own contracts.** `options.Indexes.Index<T>(properties)` and `IndexMarked<TAttribute>()` index an
  application's own scope or sortable interfaces and marker attributes.
- **Irregular plurals.** `options.Tables.Pluralize` names tables whose last word has an irregular plural.
- **Your own exception for missing references.** `EnsureReferencesExistAsync` takes a factory, or uses the context's
  `IMissingReferenceErrors`, to throw the application's own exception.
- **Aggregate invariants checked on save.** Aggregates get a `partial void EnsureInvariants()` to implement once with
  the rules that must hold however the aggregate changed. `MajalSaveChangesInterceptor` calls it for every added,
  modified or touched aggregate, after the reactions and before anything is written, and a broken rule aborts the
  save. See [Invariants](docs/aggregates.md#invariants).
- **MJ021: aggregates reference other aggregates by id.** An info analyzer reports a navigation from an entity or
  aggregate to another aggregate root, and points to `[References<T>]` instead.
- **Your own exception for blank localized text.** `TranslatableOptions.RequiredTextException` names the exception the
  generated `LocalizedText` throws.

### Changed

- `ConsumeTouched()` is implemented explicitly, like `IncrementVersion()`, so it is no longer part of an aggregate's
  own API: call it through `IAggregate`. `IAggregate` has a new member, `EnsureInvariants()`, which aggregates that
  implement the interface by hand must add.

### Removed

Features that duplicated another way of doing the same thing. The migration table in `docs/ef-core.md` lists each
replacement; none of them changes the database schema.

- `IgnoreSoftDeleteFilter()` and `IgnoreTranslatableFilter()`: use the named filters,
  `IgnoreQueryFilters(MajalQueryFilters.SoftDeleteOnly)` and `IgnoreQueryFilters(MajalQueryFilters.TranslationOnly)`,
  the same way as the scope filter.
- `UseMajal<TLocale, TContext>(this)`, its `configure` overload and `UseMajalConventions(...)`: one
  `UseMajal(this, configure)` now covers every context. It adds the scope filter for an `IScopedDbContext<TKey>` and
  the locale filter for an `ITranslatableDbContext<TLocale>`, so the type arguments are no longer needed.
- `OptionalLocalizedText`: use `Localized<string?>`, which now trims text and stores blanks as `null` the same way and
  is stored as the same JSON.
- `new TableNamingConvention(TableNamingAttribute)` and the two-argument `TableNamingConvention.TableName`: use the
  `TableNamingOptions` constructor and the optional `pluralize` argument.

### Fixed

- `LocalizedValueConvention` no longer leaves its `Majal:LocalizedValueJson` marker in the model, so it doesn't show up
  in migration snapshots.
- `EncapsulatedCollectionConvention` no longer calls EF Core's internal `SetElementType` (EF1001).
- MJ020 is listed in the analyzer release tracking file (RS2000).
- The MJ013 and MJ014 analyzers' docs named the wrong diagnostic ids.
