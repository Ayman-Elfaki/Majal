# Majal

Typed-state aggregates and self-contained feature slices for .NET 11 and C# 15, written as an attribute DSL and completed
by source generators. It starts at 0.1.0; the versions 1.x, 2.x and 4.0.0-alpha.1 on NuGet are older and deprecated.

## Commands

```bash
dotnet build Majal.slnx -warnaserror
dotnet test tests/Majal.Tests              # generators, snapshots, programs that must not compile
dotnet test tests/Majal.FunctionalTests    # the sample, Fit and Depot modules, on SQLite and PostgreSQL (needs Docker)
dotnet test samples/EShop.Tests            # the sample's own tests, written with Majal.Testing
./scripts/build.ps1                        # packs, then builds and tests the samples against the packages (or build.sh)
```

Accept an intended change of generated code, or of the sample's OpenAPI document, by running the tests with
`MAJAL_UPDATE_SNAPSHOTS=1`. After the latter, run `bun run typecheck` in `samples/EShop.Web`.

After a change in `docs/content`, run `bun scripts/generate-llms.mjs`. `DocsTests` compiles every C# example there: a page is
one program together with `tests/Majal.Tests/Docs/Shop.txt`, and a block labelled `[Does not compile]` names its error.

## Layout

- `src/Majal.Abstractions`: attributes, `Decision<T>`, value types, ports. The BCL only.
- `src/Majal`: the slice pipeline, `FieldReader`, modules, hosting and the in-memory runner for background work. Its
  package carries the generators, and Cronos.dll next to them for the check of cron expressions.
- `src/Majal.Generators.Sdk/Model`: what generators read from the source. `src/Majal.Generators`: what they write.
- `src/Majal.Generators/Analyzers`: checks on declarations and on usage. `src/Majal.CodeFixes`: quick fixes, apart because the
  compiler loads analyzers without the editor libraries.
- `src/Majal.EntityFrameworkCore`, `src/Majal.AspNetCore`: integrations, each an `IModuleVisitor` over the modules.
- `src/Majal.Wolverine`: background work stored with the commit. It uses hand-written message handlers and an
  `IEnvelopeTransaction` of its own, so neither Wolverine's code generation nor its EF Core package is needed.
- `src/Majal.Testing`: Given/When/Then and `TestApp<TContext>`, on SQLite and on a clock that the test turns.
- `src/Majal.Generators.Sdk` is also a package, for generators of others. They add to a module with `context.Contribute`,
  which writes an attribute that `MajalModules` reads at the start. `samples/Lookups` is the example.
- `samples/EShop`: the sample, in the modules Catalog, Sales and Billing with a host. The functional tests run it.
- `samples/EShop.Web`: its Nuxt application, typed from `schemas/eshop.json`, which `ShopDocumentTests` compares to the API.
- `tests/Majal.FunctionalTests/Fit`: orders, stock and coupons of a real booking system in the DSL. A new domain feature
  has to be of use there first, and to survive a round trip on both databases.
- `tests/Majal.FunctionalTests/Depot`: what background work and workflows promise, as one suite for every runner.
  `OnlinePayments.cs` is the payment of a real booking system, on a clock that the tests turn.
- `samples/EShop/Billing/Checkouts`: the workflow to copy from: a gateway that may answer late, a time limit, compensation.

## Design rules

- **Illegal states do not compile.** Every state is a type; `Start`, `Become` and `Stay` are the only ways to a new one.
  A new guarantee gets a case in `IllegalProgramTests`.
- **The markers can be trusted.** A decision method others can call must be `[Factory]` or `[Transition]` (MJ107, MJ108).
- **EF Core never sees an aggregate.** It tracks the generated row, `EfRepository` copies snapshots onto it, and only
  generated code writes rows, through `UnsafeAccessor`.
- **Who reports what.** The generator reports only what keeps it from generating: the compiler skips analyzers once a
  declaration is wrong, and a missing generated type makes it wrong. Every other check is in an analyzer, where it can be
  suppressed and fixed. A new check needs a row in `AnalyzerReleases.Unshipped.md`, a rejected program, and a near miss
  when it could raise a false alarm.
- **What belongs together is one attribute.** The one on a feature's class says when it runs and who may (`[Post<IsManager>("/x")]`);
  no route exists without a policy, so forgetting it is C#'s error CS0305. Several events, policies or modules go into one
  attribute as well, so read all type arguments (`TypesInMajal`, `FeatureModel.EventsOf`), never the first. A feature is found
  by any of `Targets.FeatureAttributes`, and `Majal.Anyone` by its symbol, never by its name.
- **What can only mean one thing is not said.** The handler is the static method named `Handle` (`FeatureModel.IsHandler`), and an
  aggregate that it takes is loaded (`IsLoaded`), so ask those two and never look for an attribute. A bare `[Load]` is MJ118.
  `[Validate]` and `[Respond]` stay, as nobody would notice a misspelled name of something optional. A forgotten trigger is
  told by its shape (`LooksLikeFeature`); a public `Handle` for an event may belong to Wolverine.
- **The `DbContext` names the modules**, and `AddMajal` takes them from there. A host that names some runs only those. An
  aggregate that nothing stores stops the start, with or without a context (`StoreCheck`).
- **Business refusals are values** (`Refused` with a stable code); exceptions are for bugs and corrupt data. A call that returns
  `Refused?` cannot be ignored, nor returned as a plain `Task` (MJ114).
- **Generated code is thin.** Behavior belongs in the runtime, where it can be read and debugged.
- **Generators cannot see each other's output**, so each reads the user's source through the shared model. Models are
  equatable records of strings and other models, never symbols.
- **A specification is a record over the row** (`ISpecification<TRow>`), and the only way to find by something else than the
  id. `[Load<T>]` fills it from the input by name and type (MJ318); the runtime adds the state, so it never says one itself. A
  list has a `Limit` (MJ319) and does not count for a policy, as an empty one would not ask it. An `IReadOnlyList<T>` is all or
  refused (`{name}_too_many`), a `Batch<T>` says whether there are more; nothing is cut off in silence.
- **`IRepository<TAggregate>` has one type.** Finding is in extension methods, where C# takes the id's type from
  `IAggregate<TId>` and the row's from `IStoredAs<TRow>`; a member could not tell. `ChangeAsync` refuses through
  `SliceContext.AnswerFor` like every load.
- **A repository finds what its unit of work has saved**, committed or not. `EfRepository` asks the database about the rest and
  checks changed rows itself with `RowCondition`, which has to mean what EF Core's SQL means, null included. A new kind of
  condition needs a line in `SpecificationTests.A_condition_means_the_same_before_the_commit_as_in_the_database`.
- **`[Unique]` is a unique index**, filtered by the states it holds in. After a failed save `UniqueRules` looks for the other row,
  as no two databases have the same error; the answer is `{name}_exists`, and `SliceRun.IsTaken` lets background work run again.
  An HTTP request never runs twice by itself. `UpdateOrder` saves the row that leaves such a state before the one that enters it.
- **201 is for what is new when it is saved** (`Version == 1`). What the generator says about it (`CreatedType`,
  `OnlyCreates`) is only for the OpenAPI document.
- **Storage follows the shape.** Flat records are columns, records with records or lists inside are one JSON column, an
  `EntityList<T>` is a child table matched by id, and an `AppendOnly<T>` is a child table that is written but never loaded.
- **The caller's scope is a query filter** that reads `ICaller` and `IScope<TKey>` from the context it runs in: the EF Core
  model is shared, so a value captured in a filter would be the first caller's for everybody. Saving checks it again.
- **A reaction acts for the user but as the application** (`[Reacts<TEvent>]`): in the same commit, outside the caller's
  scope. A refusal undoes the whole slice.
- **Background work** (`[On<TEvent>]` and `[Job]`) runs as the application, each feature for itself, at least once. It goes
  out with the commit and only then: publishing follows `SliceRun.IsCommitted`, not the answer of the slice. A refusal is
  its answer and is logged; an exception runs it again (`RetryAfter`), a lost race at once; what is committed never runs
  again. A new runner implements `IOutbox` and has to pass the Depot suite.
- **Waiting work is stored as `{module}.{Feature}`** with its input as JSON, so both are a contract with the last release.
- **A workflow is an aggregate** (`[Workflow]` in place of `[Aggregate]`) whose id is that of what it is about. Its steps
  (`[On<TEvent>]`, `[Reacts<TEvent>]`, `[Timeout]`) only decide; calls to others belong in features.
  - It starts in the commit of what it is about, by a static `[Reacts<TEvent>]` or a `[Factory]`. So a missing one means that
    there never was one, and the event is passed over. A second start is refused with `{name}_exists`.
  - Every state says what each followed event means, final ones too: a step or `[Ignores<TEvent>]` (MJ506). A state that
    can go on has a `[Timeout]` or is `Final = true` (MJ507).
  - A timer carries the deadline it was set for and does nothing when the row has another. It leaves with the commit. A
    timeout that is refused, or leaves state and deadline alone, has failed: it runs again, then goes to the dead letters.
  - What a call answers is recorded by a second job that loads the workflow in any state, as it may have moved on.
- **Limits of workflows.** The runner in memory forgets timers when it stops. A commit by hand (`IUnitOfWork`) sends no
  timers. A `[Timeout(nameof(X))]` whose `X` is null waits without a limit, and no rule warns of it. Only a refused timeout
  is run again: when a step for an `[On<TEvent>]`, or a reaction to it, refuses, that is logged and the event is gone. A
  workflow that a background feature starts passes over the events that came before it. A `[Timeout]` added later does not
  reach rows that are in the state already. Renaming a workflow or its module strands its timers. An event that a state
  ignores is not kept for the next.
- **A policy about an aggregate** (`IPolicy<Order>`) is asked after the load and before the state or version is looked at. When
  nothing is loaded for sure, nobody is allowed.
- Do not test a nullable union with a pattern like `{ }`: it looks at the value inside. Use `HasValue`.
- Loading does not run value object rules again: rules tighten over time, and old rows must still load.
- Package versions are in `Directory.Packages.props` only. Generators target Roslyn 5.9 and `netstandard2.0`.
