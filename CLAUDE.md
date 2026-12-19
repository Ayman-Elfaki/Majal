# Majal

Roslyn source generators for DDD building blocks (`src/Majal.Generators`, exposed via the `Majal` meta-package), with opt-in EF Core integration
(`src/Majal.EntityFrameworkCore` + `src/Majal.EntityFrameworkCore.Generators`), ASP.NET Core integration (`src/Majal.AspNetCore`), and Data Protection (`src/Majal.DataProtection`). The attributes and interfaces
users write against live in `src/Majal.Abstractions`, all in the `Majal`
namespace. `samples/EShop` (API) and `samples/EShop.Web` (Nuxt) exercise every feature.

## Commands

```bash
dotnet build Majal.slnx
dotnet test Majal.slnx                 # unit, functional, EF Core (SQLite) and EShop E2E tests
./scripts/build.sh                     # packs to .artifacts and builds the sample against those packages
```

The sample references the packed packages at `$(PackageVersion)` (`Directory.Build.props`). NuGet caches a version
once extracted, so bump the version (or clear `~/.nuget/packages/majal*`) before re-packing a change the sample needs.

In `samples/EShop.Web`: `bun install`, `bun run typecheck`.

In `docs/` (Nuxt 4 + Nuxt UI v4 + Nuxt Content v3 documentation site, single source of truth in `docs/content/`):
`bun install`, `bun run dev`, `bun run typecheck`, `bun run lint`, `NUXT_APP_BASE_URL=/Majal/ bun run generate`.

After a change to `docs/content/`, run `node scripts/generate-llms.mjs` to refresh `llms.txt` and `llms-full.txt` (in both the repo root and `docs/public/`).

## Design

The generated model follows the Hotel project's domain kernel:

- **Entities** get a `Guid` id assigned in code, time-ordered (UUID v7), with a `protected init` setter (`private` on
  sealed types). Equality is by runtime type and id.
- **Aggregates** (`[Aggregate]`, which implies `[Entity]` when `[Entity]` is omitted) raise `IDomainEvent`s through a protected `Raise`, mark child-only changes with a protected `Touch()`,
  and carry a `Version` concurrency token. Callers dequeue events after saving.
- **Invariants are checked at the boundary.** Aggregates implement the generated `partial void EnsureInvariants()`;
  `MajalSaveChangesInterceptor` calls `IAggregate.EnsureInvariants()` for every added, modified or touched aggregate
  before it changes any entry. Save plumbing (`ConsumeTouched`, `EnsureInvariants`, `IncrementVersion`) is implemented
  explicitly, and MJ021 reports navigations to another aggregate root (reference it by id with `[References<T>]`).
- **Persistence state is never set by callers.** `CreatedAt`/`UpdatedAt`, `DeletedAt` and `Version` have private
  setters and change through explicit methods (`IAuditable.StampCreated`, `Delete(now)`, `IAggregate.IncrementVersion`)
  that `MajalSaveChangesInterceptor` calls with one time per save from an injected `TimeProvider`.
- **Query filters are named** (`MajalQueryFilters`), so one can be lifted without the others.
- **Rules throw `DomainException` with a stable code** (`Guard.*`), lookups throw `NotFoundException`, and
  `GetAsync`/`TryGetAsync`/`GetOwnedAsync`/`TryGetOwnedAsync`/`EnsureUniqueAsync` replace hand-written queries.
  Named filter helpers `IncludeDeleted()`/`OnlyDeleted()`/`AllScopes()`/`AllLocales()`/`IgnoreMajalFilters()` lift filters selectively.
- **Scopes** (`[ScopeKey]`, `IScopedDbContext<TKey>`) are a named query filter read per query from the context.
- **Domain event reactions** (`IDomainEventReaction<TEvent>`, or `IDomainEventReaction<TEvent, TContext>` which is
  handed the saving context) run inside the save through zero-reflection `IMajalEventDispatcher`s; events stay on the
  aggregate for publishing after the commit. `[Cached]` entities invalidate their tags through `ICacheInvalidator` after the commit.
- **Status enums are state machines** (`[StateMachine]`, `[TransitionsTo]`): `TransitionTo` throws a `DomainException`
  with code `invalid_<enum>_transition`; staying in the same state is allowed.
- **Timelines** (`[Timeline]`) are an append-only `IReadOnlyList<TimelineEntry>` that `Log` replaces on every append,
  stored as one JSON column through `MajalJsonConverter`/`MajalJsonComparer` (also offered as `HasJsonConversion()`).
- **After-commit work** goes through `context.AfterCommit(...)`, which runs once the save or the explicit transaction
  commits and is dropped on failure or rollback.
- **Unified DI registration is generated**: call `services.AddMajal(majal => majal.Add<Assembly>()...)`. Each project gets
  one `majal.Add<Assembly>()` registering both its `IMajalEventDispatcher`s/reactions and its value-object `IMajalModelContributor`.
  `Majal.AspNetCore` adds `AddReadOnlyRequests()`, `AddExceptionHandler(...)`, and `Outcome<T>.ToHttpResult()`;
  `Majal.DataProtection` adds `AddDataProtection()`. Any `DbContext` can also compose
  Majal without inheriting `MajalDbContext` via `options.UseMajal(...)` and `configurationBuilder.UseMajal(this)`
  (which auto-resolves `TimeProvider` from DI and applies `TranslationFilter` parity).
- **Paging is keyset-based** (`ToKeysetPageAsync`): opaque cursors carry the edge row's key values, the id is the final
  tie breaker, and nullable keys are refused.
- **Edge cases are pinned by tests** in `tests/Majal.EntityFrameworkCore.Tests/DesignGapTests.cs`: reaction retries and
  re-entrant saves, scope writes, pooling, double registration, soft-delete cascades and uniqueness.
- **No unexpected package dependencies.** `Majal.Abstractions` has zero external dependencies; `Majal.EntityFrameworkCore` depends only on `Majal.Abstractions`, EF Core, and `Humanizer.Core`; `Majal.AspNetCore` and `Majal.DataProtection` isolate ASP.NET Core and Data Protection integrations.
- **No EF Core attributes in generated code.** Mapping lives in `MajalModelConvention` and the other conventions, so
  the generated members compile in any project, EF Core or not.

`tests/Majal.Tests/ArchitectureTests.cs` enforces the public-surface rules.

## Conventions

- Generators are `sealed` and built on the shared core in `Majal.SourceGeneration.Common/Core`:
  - `DomainEntityGenerator` consolidates class-level entity and trait generation (`[Entity]`, `[Aggregate]`, `[Auditable]`,
    `[SoftDeletable]`, `[Sortable]`, `[Timeline]`, `[Translatable]`, and derived foreign keys) into one `{HintName}.Majal.g.cs`
    per type. Standalone features (`ValueObjectGenerator`, `StateMachineGenerator`, `ScopeKeyGenerator`,
    `EncapsulatedGenerator`, `ErrorCodeCatalogGenerator`) use `FeaturePipeline.Register(Feature<TFacts, TOptions, TModel>)`:
    **Extract** (the only step that touches symbols) -> **Resolve** (with the feature's slice of `MajalOptions`) ->
    **Render** (a pure function of the model). No `Collect()` unless the output really lists every target (e.g. `ValueObjectExtensions`).
  - `TypeShape` is a target's identity: namespace, containing types, keyword and a unique hint name. Templates open
    their partial with `OpenPartialType(shape, ...)`, which writes no accessibility modifier, so the user's declaration
    decides it, and handles nesting.
  - Type references go through `ToFullyQualifiedName()` (`global::`-qualified, keywords for special types).
  - `KnownAttributes` and `DomainTraitReader` are the only way to recognise Majal attributes; don't compare names.
  - Models are equatable records (`EquatableList<T>`) of strings, bools and other models: never `ISymbol`,
    `Location` or `AttributeData` (`IncrementalityTests` checks). They hold decisions (`EmitId`, `DeclaresCreate`),
    not member lists for a template to inspect.
  - When a target can't be generated into, extraction returns a diagnostic from `MajalDiagnostics` (MJ008 not
    partial, MJ009 record, MJ010 generic single-value value object) instead of emitting code that won't compile.
- Templates derive from `BaseTemplate`; write fixed code as raw string literals through `WriteLines`, and use
  `Block(...)` rather than paired `PushIndent`/`PopIndent`.
- Input-free EF Core runtime code lives as compiled C# in `src/Majal.EntityFrameworkCore/` (`*.cs`); add runtime helpers and conventions there rather than as generator templates.
- Generators target Roslyn 4.8 and `netstandard2.0`; tests run on newer Roslyn. Package versions are in
  `Directory.Packages.props`, never in a project file.
- Every generator change gets a unit test on the generated text (`tests/Majal.Tests`, including the committed
  snapshots in `Snapshots/Verified`; accept an intended change with `MAJAL_UPDATE_SNAPSHOTS=1 dotnet test`), a row in
  `ShapeMatrixTests` for a new feature, and a behavior test that compiles and runs it (`tests/Majal.FunctionalTests`, or `tests/Majal.EntityFrameworkCore.Tests` for EF Core).
- A change to a generated member's name or type is a breaking change: update the docs' migration table
  (`docs/content/6.reference/3.migration.md`) and the EShop sample, and add a sample migration.
- Private fields are `_camelCase` (`.editorconfig`).
