# Changelog

## [0.1.0-alpha.20261223030044](https://github.com/Ayman-Elfaki/Majal/compare/v4.0.0-alpha.1...v0.1.0-alpha.20261223030044) (2026-12-23)


### Features

* start again at 0.1.0, and name every alpha after its time ([1be6843](https://github.com/Ayman-Elfaki/Majal/commit/1be6843bff0a41cae2cd4f8aeead3b6021098e61))
* start again at 0.1.0, and name every alpha after its time ([342f95e](https://github.com/Ayman-Elfaki/Majal/commit/342f95e7c0fd02b6dc8dbd286b6f54308daee04e))

## [4.0.0-alpha.1](https://github.com/Ayman-Elfaki/Majal/compare/v2.0.0-alpha.78...v4.0.0-alpha.1) (2026-12-23)


### ⚠ BREAKING CHANGES

* find the handler by its name, and load every aggregate it takes
* the DbContext alone names the modules
* a request takes the fields of a page by deriving from PageRequest
* one IRepository<TAggregate> instead of two interfaces
* combine attributes that belong together
* see uncommitted changes, refuse cut-off lists, answer 201 for what is new
* `[Repository<T>]` and MJ126 are gone. `FindAsync` and `ListAsync` of a repository take an `ISpecification<TRow>` in place of an expression.
* Majal 4 is a new design for .NET 11 and C# 15. There is no upgrade from 2.x or 3.0.
* add jobs, schedules and durable background work
* add entities, reactions, scopes, module boundaries, paging and OpenAPI
* reject illegal programs at compile time
* start Majal 4.0 with typed-state aggregates and feature slices

### Features

* a request takes the fields of a page by deriving from PageRequest ([c9679a9](https://github.com/Ayman-Elfaki/Majal/commit/c9679a9b8f56c37edea9b53f251b07e2f64c7461))
* add entities, reactions, scopes, module boundaries, paging and OpenAPI ([05af179](https://github.com/Ayman-Elfaki/Majal/commit/05af179c69c192f8fb5b8b3633722cc28081dab0))
* add jobs, schedules and durable background work ([be641ca](https://github.com/Ayman-Elfaki/Majal/commit/be641ca603381eb869348f06b4a9c275536f328d))
* add workflows with durable timeouts ([3a55067](https://github.com/Ayman-Elfaki/Majal/commit/3a5506765e674665fc4144ff5c8ee212b0ab2167))
* ChangeAsync and Decision.Refusal, and no refusal goes unnoticed ([8640e8a](https://github.com/Ayman-Elfaki/Majal/commit/8640e8ac3ecf656bf9091a1ddff8f1b886680467))
* combine attributes that belong together ([ff62435](https://github.com/Ayman-Elfaki/Majal/commit/ff62435566d20fe11f374dbe4216e5c55584a501))
* find the handler by its name, and load every aggregate it takes ([74f2641](https://github.com/Ayman-Elfaki/Majal/commit/74f26414ed7bab95f85e97626f7c246b459f9fe7))
* finish 4.0 with a modular sample, testing, a generator SDK and docs ([b694334](https://github.com/Ayman-Elfaki/Majal/commit/b694334b53181a5b3085a0f90bebba7cab596b31))
* load aggregates by specification ([8df74f3](https://github.com/Ayman-Elfaki/Majal/commit/8df74f3a8b45b7390dc067e2902fe62c7044dfd7))
* one IRepository&lt;TAggregate&gt; instead of two interfaces ([3333997](https://github.com/Ayman-Elfaki/Majal/commit/3333997e8f18b08025bc9e07caa9caac52a65ed4))
* reject illegal programs at compile time ([834dae1](https://github.com/Ayman-Elfaki/Majal/commit/834dae1aa677070041345a4cbb78cc4d4f0b0e01))
* say what may be there only once with [Unique] ([c6f3fd8](https://github.com/Ayman-Elfaki/Majal/commit/c6f3fd83df2b53437eb818c7eac4aa55cafe41b4))
* see uncommitted changes, refuse cut-off lists, answer 201 for what is new ([8ebeb06](https://github.com/Ayman-Elfaki/Majal/commit/8ebeb066d81be1d8cef50ff7013d02e06ca91436))
* start Majal 4.0 with typed-state aggregates and feature slices ([1fdb422](https://github.com/Ayman-Elfaki/Majal/commit/1fdb422fc3763988585da567a556360646b5672e))
* the DbContext alone names the modules ([ad487a2](https://github.com/Ayman-Elfaki/Majal/commit/ad487a2a29c922d3f6c2daeb5995180ba7ca92d9))


### Bug Fixes

* a refusal inside a task counts too, and every host checks its storage ([fd93d43](https://github.com/Ayman-Elfaki/Majal/commit/fd93d43bfca96c5db0500fbd08b6b10adb7ee009))

## [2.0.0-alpha.78](https://github.com/Ayman-Elfaki/Majal/compare/v1.0.0-alpha.78...v2.0.0-alpha.78) (2026-12-19)


### ⚠ BREAKING CHANGES

* put every generator on a shared core
* move the EShop sample to the redesigned API
* redesign the generators after the Hotel domain kernel

### Features

* [Encapsulated] collections generated over a private list, mapped by EF Core convention ([92833a1](https://github.com/Ayman-Elfaki/Majal/commit/92833a1c3006eebe469f072484e4e18d33a4920e))
* Actor&lt;TId&gt; for timelines, keeping who did a step by id as well as by name ([d5247d8](https://github.com/Ayman-Elfaki/Majal/commit/d5247d82b599f3088592ba38f3c4b8b24f4f5b1e))
* Add CustomerTier enum and Tier value object to Customer entity ([a696c7d](https://github.com/Ayman-Elfaki/Majal/commit/a696c7dd7bb305610983baf032f6d4ace0a153d5))
* add domain errors, query helpers and scoped query filters from Hotel ([d9a077d](https://github.com/Ayman-Elfaki/Majal/commit/d9a077d23309aa0630e20a0009a45bb5d5d7f0fb))
* add domain event reactions, cache invalidation, keyset paging and Localized&lt;T&gt; ([a054a7f](https://github.com/Ayman-Elfaki/Majal/commit/a054a7ffead9640d631ae99aa68813603627d53e))
* add last page, total count and an unfiltered cursor lookup to keyset paging ([1430cdf](https://github.com/Ayman-Elfaki/Majal/commit/1430cdf99d1deb8574cdd9ebfe05a8ae6fedff6c))
* add LLM documentation generation scripts and output files ([8f685dd](https://github.com/Ayman-Elfaki/Majal/commit/8f685dd66dc4b70310b9c65d3c4315e014a18f11))
* add Nullable property support in DtoForAttribute and DtoForOptionsAttribute, update DtoForGenerator and tests ([645eead](https://github.com/Ayman-Elfaki/Majal/commit/645eead7378163fcd9812b9742ea50447a6ef312))
* Add Ordinal EF Core generator and split Catalog module into Products/Categories ([2956c0f](https://github.com/Ayman-Elfaki/Majal/commit/2956c0ffbf6b264a63179dfc354f9640fb009ae4))
* Add support for C# 15 unions and enhance error handling ([c285f09](https://github.com/Ayman-Elfaki/Majal/commit/c285f09cb2835b7ff38d3ba4f98e1bc195dd8822))
* Add support for translatable locale types in DTO generation and template ([26b23f1](https://github.com/Ayman-Elfaki/Majal/commit/26b23f16f1ed3c2227f841c239d9f7784caaf13e))
* Add translatable options and extensions for locale management ([56156c9](https://github.com/Ayman-Elfaki/Majal/commit/56156c998f8ef7ee80dcd970d6491674126493bc))
* adopt more Hotel patterns: state machines, timelines, after-commit work and reaction registration ([66693f3](https://github.com/Ayman-Elfaki/Majal/commit/66693f383ac618e2c5e1d877e17cfae5736e53c6))
* **dto:** add DtoMember.Dto, DtoMember.AsId and NestedDtos settings ([f9a4999](https://github.com/Ayman-Elfaki/Majal/commit/f9a49994b84a288b4485eefab295a1994c4882c1))
* **dto:** rewrite the DTO generator as extract, bind and emit stages ([c677e8b](https://github.com/Ayman-Elfaki/Majal/commit/c677e8bf328515ac91561694db74a7a7f3500271))
* **dtos:** ExpectedVersion and RequiredStrings options; AssertVersion takes an IExpectedVersion request ([dd099fa](https://github.com/Ayman-Elfaki/Majal/commit/dd099fa2818c8bec1938298a8df0a4dc1dcf0b5f))
* **efcore:** [assembly: TableNaming] and [DatabaseSchema] name tables and schemas by convention ([f99f987](https://github.com/Ayman-Elfaki/Majal/commit/f99f987d22ba39a2b39d5bf049e62f824bfe8c5f))
* **efcore:** [Protected] properties stored encrypted with Data Protection, emitted only when the project has it ([e69ac4f](https://github.com/Ayman-Elfaki/Majal/commit/e69ac4f3a834246c079581d093d7a8246657d74e))
* **efcore:** [ScopeRoot] scopes an entity by its own id, and AllVisibleAsync(ids) ([4894446](https://github.com/Ayman-Elfaki/Majal/commit/489444681fa0b777fc85ac38efc3988275a43541))
* **efcore:** [Searchable] properties and Search(term), plus WhereIf ([107f6d3](https://github.com/Ayman-Elfaki/Majal/commit/107f6d3f676b47e6762753aedd613c7793212637))
* **efcore:** leave soft-deleted rows out of unique indexes ([f56fb02](https://github.com/Ayman-Elfaki/Majal/commit/f56fb0228d901c02a2dc6ff252bed64a6fa850d9))
* **efcore:** map localized values as JSON, infer indexes, and add [References&lt;T&gt;] with EnsureReferencesExistAsync and LookupAsync ([1f45e9f](https://github.com/Ayman-Elfaki/Majal/commit/1f45e9f3dd9d5db16a397939e009d6ae5105d988))
* **efcore:** optional guard against a second context of one type in a DI scope ([cf413b1](https://github.com/Ayman-Elfaki/Majal/commit/cf413b1929fbdf035439144c80045b7c6ddd0b81))
* **efcore:** read-only contexts, with an optional ASP.NET Core hint for GET/HEAD/OPTIONS requests ([d18b08e](https://github.com/Ayman-Elfaki/Majal/commit/d18b08ed8a651eebfe30aab92addef8d3bb181b1))
* **efcore:** store enums as their member names by default ([8c21954](https://github.com/Ayman-Elfaki/Majal/commit/8c21954b49f69a76454224da5b67c78be5394dc9))
* Enhance DTO mapping and projection functionality ([a696c7d](https://github.com/Ayman-Elfaki/Majal/commit/a696c7dd7bb305610983baf032f6d4ace0a153d5))
* Enhance translatable options with custom exception handling and locale management ([3a07b8b](https://github.com/Ayman-Elfaki/Majal/commit/3a07b8be51e2918897f643c95382af3fb10ac2d4))
* Extend value object functionality for enums ([a696c7d](https://github.com/Ayman-Elfaki/Majal/commit/a696c7dd7bb305610983baf032f6d4ace0a153d5))
* generate a catalog of the project's error codes and check them with MJ015/MJ016 ([1f0cc13](https://github.com/Ayman-Elfaki/Majal/commit/1f0cc132146b840b4a198aadcfe60920644b7d89))
* hand domain event reactions the context being saved ([6be86b4](https://github.com/Ayman-Elfaki/Majal/commit/6be86b43dc76b585163f0893364bbb9e733cf9df))
* Implement derived entity support with foreign key generation and add analyzer for partial class requirement ([2053a28](https://github.com/Ayman-Elfaki/Majal/commit/2053a289810e45ab76507094c680b4d06fc39d7f))
* Implement DTO generation with DtoFor and DtoForOptions attributes; ([6cc5c23](https://github.com/Ayman-Elfaki/Majal/commit/6cc5c239530e9c40c17756cf2da0eb0c0a58f4b9))
* Implement foreign key generation for navigation properties ([a696c7d](https://github.com/Ayman-Elfaki/Majal/commit/a696c7dd7bb305610983baf032f6d4ace0a153d5))
* Implement initial Todo application structure with migrations and entity configurations ([1cfcb65](https://github.com/Ayman-Elfaki/Majal/commit/1cfcb65bf8e309d4cf387cd46c4122e36f45b904))
* Implement Majal save rules for auditing, soft deletion, and modularity ([87ecc9b](https://github.com/Ayman-Elfaki/Majal/commit/87ecc9b9f69f6ea350004e0bec56af8edbb9cbcf))
* Implement TPH mapping for Issues and enhance Project creation endpoint ([0de2b7a](https://github.com/Ayman-Elfaki/Majal/commit/0de2b7a9bdc0f6dbd8279cb7bcb60c6709e8aab7))
* Introduce DtoGraph for managing DTO relationships and refactor DtoForGenerator to utilize it ([b8d3e21](https://github.com/Ayman-Elfaki/Majal/commit/b8d3e2174811a4340bb1d3cfa6462146b89c17c0))
* move the EShop sample to the redesigned API ([634bcad](https://github.com/Ayman-Elfaki/Majal/commit/634bcad3fd5c9de2f3427f570055b8a29a6fbf90))
* one declared Max{Property}Length drives the column length and the DTO's [StringLength] ([ab3bfc9](https://github.com/Ayman-Elfaki/Majal/commit/ab3bfc9a2cb0ed8fc6afd19585eaeeca9b86ba93))
* page by value-object keys and order the sample's browse endpoint by name ([12db49a](https://github.com/Ayman-Elfaki/Majal/commit/12db49a9a49e8997a88a4458f7421b74b957ded4))
* redesign the generators after the Hotel domain kernel ([171a0bd](https://github.com/Ayman-Elfaki/Majal/commit/171a0bd8d81a4a397a9009c706c43a9cb5910411))
* Refactor CI and NuGet workflows for improved packaging and testing ([1405438](https://github.com/Ayman-Elfaki/Majal/commit/14054383b0fdb7be9e87e1e77811c5c4f79951d4))
* Refactor Dto generation and enhance project structure ([efd43af](https://github.com/Ayman-Elfaki/Majal/commit/efd43af5aa0522742f3990ea7b7938a5f558f45c))
* **samples:** show the new Hotel patterns in EShop and EShop.Web ([52aca2d](https://github.com/Ayman-Elfaki/Majal/commit/52aca2dc1115eece079e1a19a9531382c1b46d56))
* suggest private setters and factories for entities (MJ017/MJ018) with a code fix ([f5d8a37](https://github.com/Ayman-Elfaki/Majal/commit/f5d8a3784e13f1145ebd1779a35a7456f480ab72))
* Update Dto generation with flattening support and enhance project structure ([1df196a](https://github.com/Ayman-Elfaki/Majal/commit/1df196a21743560e4b53f2678f2474884e980604))
* Update NuGet publish workflow and project files to streamline package creation ([ced8fcb](https://github.com/Ayman-Elfaki/Majal/commit/ced8fcb7f507db3526f758e8b38d63a4d70d976b))
* Update PackageVersion to 1.0.0-alpha.28; add functional tests for Entity and ValueObject ([a7efad8](https://github.com/Ayman-Elfaki/Majal/commit/a7efad8fac0925cbfec31224f8474a984251875e))


### Bug Fixes

* **ci:** avoid missing .artifacts NuGet source on fresh restore ([1ae6bbd](https://github.com/Ayman-Elfaki/Majal/commit/1ae6bbdee41d2bfb7f5900d2f350ebfc3d15efcc))
* **ci:** enable ContinuousIntegrationBuild only for packable projects ([ac94e2c](https://github.com/Ayman-Elfaki/Majal/commit/ac94e2c7ba1cd7ac84d247759779f19a3cb4f763))
* close the 19 design gaps found by probing edge cases ([0e8279a](https://github.com/Ayman-Elfaki/Majal/commit/0e8279a4d74221ed06cfe41db18e19702f699219))
* close Wave 1-3 generator, EF Core runtime, packaging, and doc gaps ([93a6b0b](https://github.com/Ayman-Elfaki/Majal/commit/93a6b0b58234ffe11dada7f563c9f1095c2727c7))
* don't re-emit generated runtime types in projects that share internals ([#12](https://github.com/Ayman-Elfaki/Majal/issues/12)) ([b6b71d6](https://github.com/Ayman-Elfaki/Majal/commit/b6b71d67bdd7233fddc177383eafd6286e42ccbb))
* **dto:** restore [StringLength] on DTO string members lost in the DTO generator merge ([8b09fe7](https://github.com/Ayman-Elfaki/Majal/commit/8b09fe7aa0f7aeaa91148f5ade1aac5295ab9a87))
* **efcore:** a pooled context takes its read-only state per lease, never from the root provider ([d109ca1](https://github.com/Ayman-Elfaki/Majal/commit/d109ca1854f345610cd91f3f4cefd99d617c996b))
* **efcore:** no nullable warning from the read-only options check; bump to 1.0.0-alpha.63 ([de186cb](https://github.com/Ayman-Elfaki/Majal/commit/de186cb3f607b6c555880407b1d40e9ab57140ab))
* **efcore:** start a read-only context through its options, so the derived constructor runs before the model is built ([850c008](https://github.com/Ayman-Elfaki/Majal/commit/850c00819817af6a4c94b32382c5f701e6e0cbfe))
* revert PackageVersion to 1.0.0-alpha.44 ([735adc0](https://github.com/Ayman-Elfaki/Majal/commit/735adc06ce7bbe2baee7da9418ee620d49193cb4))
* update PackageVersion to 1.0.0-alpha.45 ([324ff7d](https://github.com/Ayman-Elfaki/Majal/commit/324ff7ddaf2326af7c446000b4176898f1de9c3d))
* Update value object generic argument analyzer to support enums ([a696c7d](https://github.com/Ayman-Elfaki/Majal/commit/a696c7dd7bb305610983baf032f6d4ace0a153d5))


### Code Refactoring

* put every generator on a shared core ([76671d7](https://github.com/Ayman-Elfaki/Majal/commit/76671d718e569448673d83dadc0ae8eb55410580))

## Changelog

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
