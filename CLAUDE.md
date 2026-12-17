# Majal

Roslyn source generators for DDD building blocks (`src/Majal`), with opt-in EF Core integration
(`src/Majal.EntityFrameworkCore`) and DTO mapping (`src/Majal.DataTransferObjects`). The attributes and interfaces
users write against live in `src/Majal.Types` (and `src/Majal.DataTransferObjects.Types`), all in the `Majal`
namespace. `samples/EShop` (API) and `samples/EShop.Web` (Nuxt) exercise every feature.

## Commands

```bash
dotnet build Majal.slnx
dotnet test Majal.slnx                 # unit, functional, EF Core (SQLite), DTO and EShop E2E tests
./scripts/build.sh                     # packs to .artifacts and builds the sample against those packages
```

The sample references the packed packages at `$(PackageVersion)` (`Directory.Build.props`). NuGet caches a version
once extracted, so bump the version (or clear `~/.nuget/packages/majal*`) before re-packing a change the sample needs.

In `samples/EShop.Web`: `bun install`, `bun run typecheck`.

After a change to the docs, run `node scripts/generate-llms.mjs` to refresh `llms.txt` and `llms-full.txt`.

## Design

The generated model follows the Hotel project's domain kernel:

- **Entities** get a `Guid` id assigned in code, time-ordered (UUID v7), with a `protected init` setter (`private` on
  sealed types). Equality is by runtime type and id.
- **Aggregates** raise `IDomainEvent`s through a protected `Raise`, mark child-only changes with a protected `Touch()`,
  and carry a `Version` concurrency token. Callers dequeue events after saving.
- **Persistence state is never set by callers.** `CreatedAt`/`UpdatedAt`, `DeletedAt` and `Version` have private
  setters and change through explicit methods (`IAuditable.StampCreated`, `Delete(now)`, `IAggregate.IncrementVersion`)
  that `MajalSaveChangesInterceptor` calls with one time per save from an injected `TimeProvider`.
- **Query filters are named** (`MajalQueryFilters`), so one can be lifted without the others.
- **Rules throw `DomainException` with a stable code** (`Guard.*`), lookups throw `NotFoundException`, and
  `GetAsync`/`GetOwnedAsync`/`EnsureUniqueAsync` replace hand-written queries.
- **Scopes** (`[ScopeKey]`, `IScopedDbContext<TKey>`) are a named query filter read per query from the context.
- **Domain event reactions** (`IDomainEventReaction<TEvent>`, or `IDomainEventReaction<TEvent, TContext>` which is
  handed the saving context) run inside the save; events stay on the aggregate for
  publishing after the commit. `[Cached]` entities invalidate their tags through `ICacheInvalidator` after the commit.
- **Status enums are state machines** (`[StateMachine]`, `[TransitionsTo]`): `TransitionTo` throws a `DomainException`
  with code `invalid_<enum>_transition`; staying in the same state is allowed.
- **Timelines** (`[Timeline]`) are an append-only `IReadOnlyList<TimelineEntry>` that `Log` replaces on every append,
  stored as one JSON column through `MajalJsonConverter`/`MajalJsonComparer` (also offered as `HasJsonConversion()`).
- **After-commit work** goes through `context.AfterCommit(...)`, which runs once the save or the explicit transaction
  commits and is dropped on failure or rollback.
- **Reactions are registered by generated code**: each project gets `Add<Assembly>DomainEventReactions()`.
- **Paging is keyset-based** (`ToKeysetPageAsync`): opaque cursors carry the edge row's key values, the id is the final
  tie breaker, and nullable keys are refused.
- **Edge cases are pinned by tests** in `tests/Majal.EntityFrameworkCore.Tests/DesignGapTests.cs`: reaction retries and
  re-entrant saves, scope writes, pooling, double registration, soft-delete cascades and uniqueness.
- **No new package dependencies.** Generated code uses only the BCL and EF Core; app services such as reactions and
  the cache invalidator are resolved from the context's application service provider.
- **No EF Core attributes in generated code.** Mapping lives in `MajalModelConvention` and the other conventions, so
  the generated members compile in any project, EF Core or not.

`tests/Majal.Tests/ArchitectureTests.cs` enforces the public-surface rules.

## Conventions

- Generators are `sealed`, incremental (`ForAttributeWithMetadataName`), and keep their pipeline data in equatable
  records (`EquatableList<T>`). Templates write fully qualified names (`global::System.Guid`) through the constants in
  `Majal.SourceGeneration.Common/Constants.cs`.
- Generators target Roslyn 4.8 and `netstandard2.0`; tests run on newer Roslyn. Package versions are in
  `Directory.Packages.props`, never in a project file.
- Every generator change gets a unit test on the generated text (`tests/Majal.Tests`) and a behavior test that
  compiles and runs it (`tests/Majal.FunctionalTests`, or `tests/Majal.EntityFrameworkCore.Tests` for EF Core).
- A change to a generated member's name or type is a breaking change: update the docs' migration table
  (`docs/ef-core.md`) and the EShop sample, and add a sample migration.
- Private fields are `_camelCase` (`.editorconfig`).
