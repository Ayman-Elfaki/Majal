# Modules Guide

Majal brings modular monolith conventions into the compiler and EF Core runtime:

1. **Module declaration & automatic DI wiring** (`[Module]`, `IMajalModule`, `Add<Assembly>()`).
2. **Database schema binding** (`Schema = "..."` integrated with `TableNamingConvention`).
3. **Compile-time boundary enforcement** (`MJ022`–`MJ026`, `[ModuleInternal]`).
4. **Typed module settings** (`ModuleSettingRecord<TScopeKey>`, `[SettingSection]`, `ISettingSection<TSelf>`, `ModuleSettingsConvention`, `ModuleSettingsStore`).

## Declaring a Module

Modules can be declared on a class (recommended when registering services) or at the assembly level.

### Class-based module

Decorate a class inside the module's root namespace with `[Module]`. Implement `IMajalModule` (or declare a `public`/`internal static void ConfigureServices(IServiceCollection)` method on a static class):

```csharp
using Majal;
using Microsoft.Extensions.DependencyInjection;

namespace MyApp.Catalog;

[Module(Schema = "catalog")]
public sealed class CatalogModule : IMajalModule
{
    public static void ConfigureServices(IServiceCollection services)
    {
        services.AddScoped<CatalogService>();
    }
}
```

The module name defaults to the class name without a trailing `Module` suffix (`CatalogModule` -> `Catalog`), and its root namespace defaults to the class's namespace (`MyApp.Catalog`).

To allow dependencies on other modules, use `DependsOn` (type-safe) or `DependsOnNames`:

```csharp
[Module(Schema = "sales", DependsOn = [typeof(CatalogModule)])]
public static class SalesModule
{
    public static void ConfigureServices(IServiceCollection services)
    {
        services.AddScoped<OrderService>();
    }
}
```

For read-only modules (such as reporting) that may read from any module, set `Unrestricted = true`:

```csharp
[Module(Unrestricted = true)]
public sealed class ReportingModule : IMajalModule
{
    public static void ConfigureServices(IServiceCollection services)
    {
        services.AddScoped<ReportService>();
    }
}
```

### Assembly-level module

You can also declare modules without a class (or mix both styles):

```csharp
[assembly: Module("Catalog", Namespace = "MyApp.Catalog", Schema = "catalog")]
[assembly: Module("Sales", Namespace = "MyApp.Sales", Schema = "sales", DependsOnNames = ["Catalog"])]
```

## Automatic DI Registration

When you call `services.AddMajal(majal => majal.Add<Assembly>())`, Majal's generated extension discovers every reachable `IMajalModule` and `[Module]` class declaring `static void ConfigureServices(IServiceCollection)`, orders them topologically so dependencies run before dependents, and invokes each `ConfigureServices` **once** (guarded by a private marker descriptor so calling `Add<Assembly>()` repeatedly is safe).

## Database Schema Binding

When `[Module(Schema = "catalog")]` is placed on a class, Majal's `ModuleSchemaGenerator` emits `[assembly: DatabaseSchema("catalog", Namespace = "MyApp.Catalog")]` (unless an explicit `[assembly: DatabaseSchema(..., Namespace = "...")]` already exists for that namespace).

`TableNamingConvention` also reads `[assembly: Module(..., Namespace = "...", Schema = "...")]` directly, with explicit `[DatabaseSchema]` winning on equal namespace length.

## Compile-Time Boundary Diagnostics

Once an assembly declares at least one `[Module]`, Majal enforces boundaries at compile time:

| ID | Severity | Description |
| --- | --- | --- |
| `MJ022` | Warning | Cross-module dependency not listed in `DependsOn` / `DependsOnNames` (and caller is not `Unrestricted`). |
| `MJ023` | Error | Cyclic module dependency graph or unknown module name in `DependsOnNames`. |
| `MJ024` | Warning | Cross-module reference to an internal namespace or `[ModuleInternal]` type (enforced even for `DependsOn` and `Unrestricted = true`). |
| `MJ025` | Warning | Cross-module query against another module's `DbSet<TEntity>` property or `DbContext.Set<TEntity>()`. |
| `MJ026` | Error | Invalid `[Module]` declaration (assembly-level missing `Namespace`, duplicate name/namespace, or `DependsOn` type missing `[Module]`). |

By default, sub-namespaces containing `Persistence`, `Portal`, `Public`, or `Endpoints` are treated as internal. Customize them per module with `InternalNamespaces`:

```csharp
[Module(InternalNamespaces = ["Persistence", "Internal"])]
```

To hide a `public` type inside a module from other modules, decorate it with `[ModuleInternal]`:

```csharp
[ModuleInternal]
public sealed class InternalCatalogHelper { }
```

Raise any warning to an error in `.editorconfig`:

```ini
dotnet_diagnostic.MJ022.severity = error
dotnet_diagnostic.MJ024.severity = error
dotnet_diagnostic.MJ025.severity = error
```

## Settings (`ISettings<T>`)

Declare a database-backed, strongly-typed settings section with `[Settings]` — no `*Setting` entity subclass, no `DbSet`, and no `*SettingsStore` required:

```csharp
[Settings("payments", Scoped = true)]
public sealed record PaymentSettings(bool OnlineEnabled = true, int MaxRetries = 3)
{
    public void Validate() =>
        Guard.Against(MaxRetries < 0, "MaxRetries cannot be negative.", "invalid_max_retries");
}
```

Inject `ISettings<PaymentSettings>` directly into services or endpoints:

```csharp
public sealed class CheckoutService(ISettings<PaymentSettings> settings)
{
    public async Task PayAsync(CancellationToken ct)
    {
        var current = await settings.GetAsync(ct); // scope ?? global ?? default
    }
}
```

- **Single shared table**: `SettingsConvention` (enabled by default as `MajalConventions.Settings`) automatically registers `MajalSettingEntry` on table `majal_settings` (configurable via `options.Settings`) with a unique index on `(Module, SectionKey, ScopeKey)` — **one migration total**, regardless of how many settings sections you add.
- **Zero reflection**: Majal emits `ISettingsDefinition<T>` with the owning module name (inferred from `[Module]`), section key (inferred from the snake_case type name without `Settings`), default factory (`static Default` or parameterless/defaulted constructor), and validation call (`Validated()` or `Validate()`).
- **Auto-bound `DbContext`**: Assemblies with a single concrete `DbContext` bind `IMajalSettingsContext` automatically; otherwise call `majal.UseSettingsDbContext<MyDbContext>()`.
- **Operations**: `GetAsync`, `GetForEditAsync` (returns `VersionedSetting<T>`), `SaveAsync` (optimistic concurrency via `expectedVersion`), and `DeleteOverrideAsync`, with `Guid` extension overloads and post-commit cache invalidation when `IMajalSettingsCache` is registered.
- **Validation (`MJ030`)**: Reports abstract/static/generic/inaccessible `[Settings]` types, missing default factory, and duplicate `(Module, SectionKey)` keys at compile time.

## Automatic Service Registration

Instead of manually writing `services.AddScoped<...>()` / `services.AddSingleton<...>()` inside each module's `ConfigureServices` method, decorate service classes directly with `[Scoped]`, `[Singleton]`, or `[Transient]` (and generic contract forms `[Scoped<TService>]`, `[Singleton<TService>]`, `[Transient<TService>]`):

```csharp
[Scoped]
public sealed class StoreSettingsStore(EShopDbContext db)
    : ModuleSettingsStore<StoreSetting, Guid?>(db, "stores") { ... }

[Singleton, Singleton<ICacheInvalidator>]
public sealed class InMemoryCacheInvalidator : ICacheInvalidator { ... }

[Scoped<ILocaleProvider<string>>]
public class HttpLocaleProvider(IHttpContextAccessor accessor) : ILocaleProvider<string> { ... }
```

When an assembly declares any service attribute, Majal generates `Add<Assembly>Services(this IServiceCollection)` and calls it automatically from `Add<Assembly>(this IMajalBuilder)`:

- **Shared-instance forwarding**: Combining `[Singleton, Singleton<I>]` or `[Scoped, Scoped<I>]` (unkeyed, same lifetime) registers the concrete type via `TryAdd` and forwards `I` to `sp.GetRequiredService<Concrete>()` so both resolve to the same instance.
- **Multi-implementation contracts**: Multiple classes decorated with `[Scoped<IPort>]` are registered with `TryAddEnumerable` so `IEnumerable<IPort>` resolves all of them.
- **Keyed services**: Set `Key = ...` on any attribute (for example `[Transient<IHandler>(Key = "primary")]`) for keyed DI registration (`string`, primitives, enums, and `typeof(...)` supported).
- **Idempotent**: Repeated calls to `Add<Assembly>()` or `Add<Assembly>Services()` only register services once.

### Service registration diagnostics

| ID | Severity | Description |
| --- | --- | --- |
| `MJ027` | Error | Service attribute applied to an abstract, static, open generic, or inaccessible class. |
| `MJ028` | Error | Decorated class does not implement or derive from `TService`. |
| `MJ029` | Warning | Captive dependency: a `[Singleton]` service constructor injects a `[Scoped]` service or contract. |
