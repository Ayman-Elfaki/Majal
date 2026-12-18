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
  options, through `MajalDbContext.ConfigureMajal`, `UseMajal(..., configure)`, or `UseMajalConventions(...)` on any
  `DbContext`.
- **Collections as jsonb.** `options.Collections` sets the JSON column type, the serializer options, and whether lists
  of primitives are stored as JSON too.
- **Indexes for your own contracts.** `options.Indexes.Index<T>(properties)` and `IndexMarked<TAttribute>()` index an
  application's own scope or sortable interfaces and marker attributes.
- **Irregular plurals.** `options.Tables.Pluralize` names tables whose last word has an irregular plural.
- **Your own exception for missing references.** `EnsureReferencesExistAsync` takes a factory, or uses the context's
  `IMissingReferenceErrors`, to throw the application's own exception.
- **Your own exception for blank localized text.** `TranslatableOptions.RequiredTextException` names the exception the
  generated `LocalizedText` throws.

### Fixed

- `LocalizedValueConvention` no longer leaves its `Majal:LocalizedValueJson` marker in the model, so it doesn't show up
  in migration snapshots.
- `EncapsulatedCollectionConvention` no longer calls EF Core's internal `SetElementType` (EF1001).
- MJ020 is listed in the analyzer release tracking file (RS2000).
