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

## Typed Module Settings

Majal generalizes Hotel's `SettingRecord` / `ISettingSection` / `ModuleSettingsStore` into a scope-aware settings pattern:

### 1. Define the persisted entity

```csharp
public sealed class BillingSetting : ModuleSettingRecord<Guid?>
{
    private BillingSetting() { }

    private BillingSetting(string sectionKey, Guid? scopeKey, string payloadJson)
        : base(sectionKey, scopeKey, payloadJson) { }

    public static BillingSetting Create(string sectionKey, Guid? scopeKey, string payloadJson) =>
        new(sectionKey, scopeKey, payloadJson);
}
```

Use the non-generic `ModuleSettingRecord` base class for global-only or `string`-scoped settings.

`ModuleSettingsConvention` (enabled by default as `MajalConventions.ModuleSettings`) automatically maps each concrete `ModuleSettingRecord<TScopeKey>` to table `settings` in its module's schema, constrains `SectionKey` to `MaxSectionKeyLength` (80), maps `PayloadJson` to column `payload` (with optional `options.ModuleSettings.ColumnType`), and adds a unique index `ix_settings_section_scope` on `(SectionKey, ScopeKey)`.

### 2. Define a typed section

```csharp
[SettingSection("payments", SupportsScopeOverride = true)]
public sealed record PaymentSettings(bool OnlineEnabled, int MaxRetries) : ISettingSection<PaymentSettings>
{
    public static PaymentSettings Default => new(true, 3);

    public PaymentSettings Validated()
    {
        Guard.Against(MaxRetries < 0, "MaxRetries cannot be negative.", "invalid_max_retries");
        return this;
    }
}
```

### 3. Define a store

```csharp
public sealed class BillingSettingsStore(DbContext db, IMajalSettingsCache? cache = null)
    : ModuleSettingsStore<BillingSetting, Guid?>(db, "billing", cache)
{
    protected override BillingSetting CreateEntity(string sectionKey, Guid? scopeKey, string payloadJson) =>
        BillingSetting.Create(sectionKey, scopeKey, payloadJson);
}
```

Available operations:

- `GetAsync<TSection>(ct, scopeKey, fallback)`: resolves `scope ?? global ?? default` (cached when `IMajalSettingsCache` is supplied).
- `GetForEditAsync<TSection>(ct, scopeKey, fallback)`: returns `VersionedSetting<TSection>` (`Values`, `Version`, `IsOverridden`, `UpdatedAt`).
- `SaveAsync<TSection>(values, ct, expectedVersion, scopeKey)`: runs `Validated()`, checks optimistic concurrency (`expectedVersion`), persists, and invalidates the cache after commit via `Db.AfterCommit(...)`.
- `DeleteScopeOverrideAsync<TSection>(scopeKey, ct, expectedVersion)`: removes a scope override and invalidates its cache entry after commit.

Override `ValidateScopeAsync` to verify a scope key exists, or `AcquireLockAsync` to acquire a database advisory lock before inserting a missing row.
