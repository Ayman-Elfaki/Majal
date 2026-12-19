<div align="center">
    <img src="assets/logo.svg" alt="Majal Logo" width="200" />
</div>

--- 

<div align="center" style="margin-top: 20px;">

[![stable](https://img.shields.io/nuget/vpre/Majal.svg?label=alpha)](https://www.nuget.org/packages/Majal/)
[![license](https://img.shields.io/github/license/Ayman-Elfaki/Majal.svg)]()

</div>


## Overview
Majal is a **C# source generator library** that helps you implement Domain-Driven Design (DDD) patterns with minimal boilerplate. It provides source generators for:

- **Entities** (time-ordered UUID v7 ids, identity equality and comparison helpers)
- **Aggregates** (raised domain events, reactions that run inside the save, child-change tracking and an optimistic concurrency version)
- **Value Objects** (with equality and comparison helpers)
- **Soft deletes** (`DeletedAt`, `Delete`/`Restore` and a named query filter)
- **Auditables** (`CreatedAt`/`UpdatedAt`, stamped on save from a `TimeProvider`)
- **Translatables** (translation rows, and inline `LocalizedText` and `Localized<T>` values)
- **Sortables** (`SortOrder`, `MoveTo` and one-statement reordering)
- **Scopes** (`[ScopeKey]` tenant, branch or owner keys with a named query filter, and `GetOwnedAsync`)
- **State machines** (`[StateMachine]` status enums with `TransitionTo`, `CanTransitionTo` and `NextStates`)
- **Timelines** (an append-only `Timeline` of lifecycle steps with `Log`, stored as one JSON column)
- **Domain errors** (`Guard`, `DomainException` with stable codes, `NotFoundException`, `ConflictException`, `ForbiddenException`)
- **EF Core helpers** (keyset pagination with `ToKeysetPageAsync`, `[Cached]` tag invalidation and `AfterCommit` work after commit, `AssertVersion`, JSON columns, `LikePattern`, and generated registration of domain event reactions)

The library ships as a set of Roslyn analyzer/source generator packages that can be referenced from any .NET project.

The design follows a production modular monolith's domain kernel: ids assigned in code, rules inside the domain,
persistence concerns (timestamps, soft deletes, versions) applied in one place on save, and named query filters that
can be lifted one at a time. Upgrading from an earlier alpha? See
[Migration Guide](https://ayman-elfaki.github.io/Majal/reference/migration).

## NuGet Packages

The core generators live in `Majal`. EF Core integration is a separate, opt-in package so you only take the dependencies you need:

```xml
<PackageReference Include="Majal" Version="<VERSION>" />

<!-- optional: EF Core interceptors, conventions, and value converters -->
<PackageReference Include="Majal.EntityFrameworkCore" Version="<VERSION>" />
```

Each package contains its generators and the required analyzer DLLs.

## Building the Project

The solution targets **.NET Standard 2.0** and can be built with the .NET CLI:

```bash
# Restore packages
dotnet restore

# Build the generators
dotnet build src/Majal/Majal.csproj -c Release
```

The generated analyzer DLL will be placed in `src/Majal/bin/Debug/netstandard2.0/` (or `Release` folder).

To build the samples against locally generated packages, run this from the repository root:

```powershell
./scripts/build.ps1
```

The script writes the packages to `.artifacts`, restores the sample from that local feed, and builds it in Release configuration.

## Running Tests

The repository contains three test projects: `Majal.Tests` (generator/analyzer unit tests), `Majal.FunctionalTests` (compiled runtime behavior), and `Majal.EntityFrameworkCore.Tests` (EF Core interceptor/convention/value-converter integration tests against a real SQLite database), plus `EShop.E2ETests`. Run them all with:

```bash
dotnet test Majal.slnx
```

## Samples

- [`samples/EShop`](samples/EShop) -- an ASP.NET Core + Wolverine.Http API exercising every Majal generator
  feature (entities, aggregates, value objects, translatables, soft-deletables, auditables, sort orders, an order
  status state machine with a timeline, a domain event reaction with generated registration, after-commit
  publishing, version checks, and escaped search) over EF
  Core/SQLite.
- [`samples/EShop.Web`](samples/EShop.Web) -- a Nuxt UI front end for the EShop API, calling it through
  [nuxt-api-party](https://nuxt-api-party.byjohann.dev/)'s server-side proxy.

Run the API first (`dotnet run --project samples/EShop`), then the web app
(`bun install && bun run dev` from `samples/EShop.Web`).

## EF Core Integration

Majal's EF Core package centralizes the registration of model conventions, value-object converters, named query filters and the interceptors (domain event reactions, save rules, cache invalidation) through `MajalDbContext<TLocale>`.

```csharp
public sealed class AppDbContext(
    DbContextOptions<AppDbContext> options,
    ILocaleProvider<CultureInfo> localeProvider)
    : MajalDbContext<CultureInfo>(options, localeProvider.GetCurrentLocale())
{
    public DbSet<Product> Products => Set<Product>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        base.ConfigureConventions(builder);
        builder.Properties<CultureInfo>().HaveConversion<CultureInfoValueConverter>();
    }
}
```

This keeps the context setup consistent and removes the need to manually register the generated conventions and interceptors in each `DbContext`. Override `TimeProvider` on the context to control the clock used for audit and deletion times.

## Documentation

Browse the interactive documentation, search, and hands-on tutorials at **[ayman-elfaki.github.io/Majal](https://ayman-elfaki.github.io/Majal/)**:

- [Getting Started](https://ayman-elfaki.github.io/Majal/getting-started) ([`docs/content/1.getting-started`](docs/content/1.getting-started))
- [Domain Modeling](https://ayman-elfaki.github.io/Majal/domain-modeling/entities) — Entities, Aggregates, Value Objects, State Machines, Timelines, Errors & `Outcome<T>`
- [Entity Traits](https://ayman-elfaki.github.io/Majal/entity-traits/auditables) — Auditables, Soft Deletes, Translatables, Scopes, Sortables
- [Integrations](https://ayman-elfaki.github.io/Majal/integrations/ef-core) — EF Core, Querying & Caching, Modularity & Settings, ASP.NET Core, Data Protection
- [Tutorials](https://ayman-elfaki.github.io/Majal/tutorials) — 5-part hands-on guide from first domain to modular monolith
- [Reference](https://ayman-elfaki.github.io/Majal/reference/attributes) — Attributes & Interfaces, Diagnostics (`MJ001`–`MJ030`), Migration Guide
- Machine-readable docs for AI assistants: [`llms.txt`](llms.txt) · [`llms-full.txt`](llms-full.txt)


## Contributing

Contributions are welcome! Feel free to open issues or submit pull requests.

## License
This project is licensed under the MIT License.
