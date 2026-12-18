using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

[assembly: Majal.Module("SettingsTestBilling", Namespace = "Majal.EntityFrameworkCore.Tests.ModuleFixtures.Billing", Schema = "billing")]
[assembly: Majal.Module("SettingsTestOverride", Namespace = "Majal.EntityFrameworkCore.Tests.ModuleFixtures.Overridden", Schema = "from_module")]
[assembly: Majal.DatabaseSchema("from_explicit", Namespace = "Majal.EntityFrameworkCore.Tests.ModuleFixtures.Overridden")]

namespace Majal.EntityFrameworkCore.Tests.ModuleFixtures.Billing
{
    public sealed class InvoiceEntity
    {
        public Guid Id { get; set; }
    }

    [Settings("payments", Scoped = true)]
    public sealed record PaymentSettings(bool OnlineEnabled = true, int MaxRetries = 3)
    {
        public void Validate() =>
            Guard.Against(MaxRetries < 0, "MaxRetries cannot be negative.", "invalid_max_retries");
    }

    [Settings("wallets")]
    public sealed record WalletSettings(bool Enabled = false);
}

namespace Majal.EntityFrameworkCore.Tests.ModuleFixtures.DiCatalog
{
    public sealed record ModuleOrderEntry(string Name);

    [Module("DiCatalog")]
    public static class DiCatalogModule
    {
        public static void ConfigureServices(IServiceCollection services) =>
            services.AddSingleton(new ModuleOrderEntry("Catalog"));
    }
}

namespace Majal.EntityFrameworkCore.Tests.ModuleFixtures.DiBilling
{
    using Majal.EntityFrameworkCore.Tests.ModuleFixtures.DiCatalog;

    [Module("DiBilling", DependsOn = [typeof(DiCatalogModule)])]
    public sealed class DiBillingModule : IMajalModule
    {
        public static void ConfigureServices(IServiceCollection services) =>
            services.AddSingleton(new ModuleOrderEntry("Billing"));
    }
}

namespace Majal.EntityFrameworkCore.Tests.ModuleFixtures.Overridden
{
    public sealed class SampleEntity
    {
        public Guid Id { get; set; }
    }
}

namespace Majal.EntityFrameworkCore.Tests
{
    using Majal.EntityFrameworkCore.Tests.ModuleFixtures.Billing;
    using Majal.EntityFrameworkCore.Tests.ModuleFixtures.DiCatalog;
    using Majal.EntityFrameworkCore.Tests.ModuleFixtures.Overridden;

    public sealed class ModuleSettingsTests : IDisposable
    {
        private readonly SqliteConnection _connection;

        public ModuleSettingsTests()
        {
            _connection = new SqliteConnection("Data Source=:memory:");
            _connection.Open();
        }

        public void Dispose() => _connection.Dispose();

        [Fact]
        public void TableNamingConvention_ReadsModuleSchema_AndPrefersExplicitDatabaseSchema()
        {
            using var db = CreateContext();
            var model = db.Model;

            var invoice = model.FindEntityType(typeof(InvoiceEntity))!;
            Assert.Equal("billing", invoice.GetSchema());

            var overridden = model.FindEntityType(typeof(SampleEntity))!;
            Assert.Equal("from_explicit", overridden.GetSchema());
        }

        [Fact]
        public void SettingsConvention_AutoRegistersMajalSettingEntry_WithoutDbSet()
        {
            using var db = CreateContext();
            var entity = db.Model.FindEntityType(typeof(MajalSettingEntry))!;

            Assert.Equal("majal_settings", entity.GetTableName());

            var module = entity.FindProperty(nameof(MajalSettingEntry.Module))!;
            Assert.Equal(MajalSettingEntry.MaxModuleLength, module.GetMaxLength());
            Assert.False(module.IsNullable);

            var sectionKey = entity.FindProperty(nameof(MajalSettingEntry.SectionKey))!;
            Assert.Equal(MajalSettingEntry.MaxSectionKeyLength, sectionKey.GetMaxLength());
            Assert.False(sectionKey.IsNullable);

            var payload = entity.FindProperty(nameof(MajalSettingEntry.PayloadJson))!;
            Assert.Equal("payload", payload.GetColumnName());
            Assert.False(payload.IsNullable);

            var index = entity.GetIndexes().Single(i => i.Properties.Count == 3);
            Assert.True(index.IsUnique);
            Assert.Equal("ix_majal_settings_module_section_scope", index.GetDatabaseName());
        }

        [Fact]
        public async Task ISettings_HandlesDefaultsGlobalOverridesConcurrencyValidationAndDi()
        {
            var ct = TestContext.Current.CancellationToken;
            var branchId = Guid.NewGuid();

            var services = new ServiceCollection();
            services.AddDbContext<ModuleTestDbContext>(o => o.UseSqlite(_connection));
            services.AddMajal(majal => majal
                .AddMajalEntityFrameworkCoreTests()
                .UseSettingsDbContext<ModuleTestDbContext>());

            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ModuleTestDbContext>();
            await db.Database.EnsureCreatedAsync(ct);

            var payments = scope.ServiceProvider.GetRequiredService<ISettings<PaymentSettings>>();
            var wallets = scope.ServiceProvider.GetRequiredService<ISettings<WalletSettings>>();

            // Default fallback before any row exists.
            var initial = await payments.GetAsync(ct);
            Assert.Equal(new PaymentSettings(true, 3), initial);

            var initialEdit = await payments.GetForEditAsync(ct);
            Assert.Equal(0u, initialEdit.Version);
            Assert.False(initialEdit.IsOverridden);

            // Validation throws DomainException directly.
            var ex = await Assert.ThrowsAsync<DomainException>(() =>
                payments.SaveAsync(new PaymentSettings(true, -1), ct));
            Assert.Equal("invalid_max_retries", ex.Code);

            // Non-scoped section rejects scope key.
            await Assert.ThrowsAsync<DomainException>(() =>
                wallets.SaveAsync(new WalletSettings(true), ct, expectedVersion: null, scopeKey: branchId));

            // Save global value.
            await payments.SaveAsync(new PaymentSettings(false, 5), ct);
            await db.SaveChangesAsync(ct);

            Assert.Equal(new PaymentSettings(false, 5), await payments.GetAsync(ct));
            Assert.Equal(new PaymentSettings(false, 5), await payments.GetAsync(ct, branchId));
            Assert.Equal(0u, (await payments.GetForEditAsync(ct)).Version);

            // Save branch override.
            await payments.SaveAsync(new PaymentSettings(true, 2), ct, expectedVersion: null, scopeKey: branchId);
            await db.SaveChangesAsync(ct);

            Assert.Equal(new PaymentSettings(true, 2), await payments.GetAsync(ct, branchId));
            Assert.Equal(new PaymentSettings(false, 5), await payments.GetAsync(ct));

            var overrideEdit = await payments.GetForEditAsync(ct, branchId);
            Assert.True(overrideEdit.IsOverridden);
            Assert.Equal(0u, overrideEdit.Version);

            // Update override increments version to 1.
            await payments.SaveAsync(new PaymentSettings(true, 4), ct, expectedVersion: 0u, scopeKey: branchId);
            await db.SaveChangesAsync(ct);
            Assert.Equal(1u, (await payments.GetForEditAsync(ct, branchId)).Version);

            // Mismatched expectedVersion throws DbUpdateConcurrencyException.
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
                payments.SaveAsync(new PaymentSettings(false, 9), ct, expectedVersion: 99, scopeKey: branchId));

            // Delete override falls back to global.
            Assert.True(await payments.DeleteOverrideAsync(branchId, ct, expectedVersion: 1u));
            await db.SaveChangesAsync(ct);
            Assert.Equal(new PaymentSettings(false, 5), await payments.GetAsync(ct, branchId));
        }

        [Fact]
        public async Task ISettings_InvalidatesCacheAfterCommit_AndNotOnRollback()
        {
            var ct = TestContext.Current.CancellationToken;
            var cache = new InMemorySettingsCache();

            var services = new ServiceCollection();
            services.AddSingleton<IMajalSettingsCache>(cache);
            services.AddDbContext<ModuleTestDbContext>(o => o.UseSqlite(_connection));
            services.AddMajal(majal => majal
                .AddMajalEntityFrameworkCoreTests()
                .UseSettingsDbContext<ModuleTestDbContext>());

            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ModuleTestDbContext>();
            await db.Database.EnsureCreatedAsync(ct);

            var payments = scope.ServiceProvider.GetRequiredService<ISettings<PaymentSettings>>();

            // Populate cache with default.
            Assert.True((await payments.GetAsync(ct)).OnlineEnabled);

            // Rollback must not invalidate cache.
            await using (var tx = await db.Database.BeginTransactionAsync(ct))
            {
                await payments.SaveAsync(new PaymentSettings(false, 1), ct);
                await db.SaveChangesAsync(ct);
                await tx.RollbackAsync(ct);
            }

            Assert.Empty(cache.InvalidatedKeys);
            Assert.True((await payments.GetAsync(ct)).OnlineEnabled);

            // Committed save invalidates cache after commit.
            db.ChangeTracker.Clear();
            await payments.SaveAsync(new PaymentSettings(false, 7), ct);
            await db.SaveChangesAsync(ct);

            Assert.Contains("settingstestbilling:payments:global", cache.InvalidatedKeys);
            Assert.Equal(new PaymentSettings(false, 7), await payments.GetAsync(ct));
        }

        [Fact]
        public async Task ISettings_ResolvesAmbientScope_FromScopedDbContext()
        {
            var ct = TestContext.Current.CancellationToken;
            var storeId = Guid.NewGuid();
            using var db = CreateContext(DataScope<Guid>.To(storeId));
            await db.Database.EnsureCreatedAsync(ct);

            var services = new ServiceCollection();
            services.AddScoped(_ => db);
            services.AddMajal(majal => majal
                .AddMajalEntityFrameworkCoreTests()
                .UseSettingsDbContext<ModuleTestDbContext>());

            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            var payments = scope.ServiceProvider.GetRequiredService<ISettings<PaymentSettings>>();

            await payments.SaveAsync(new PaymentSettings(false, 5), ct);
            await payments.SaveAsync(new PaymentSettings(true, 99), ct, expectedVersion: null, scopeKey: storeId);
            await db.SaveChangesAsync(ct);

            // Ambient scope automatically picks the override for storeId.
            Assert.Equal(new PaymentSettings(true, 99), await payments.GetAsync(ct));
        }

        [Fact]
        public void AddAssembly_WiresModulesInTopologicalOrder_Once()
        {
            var services = new ServiceCollection();
            services.AddMajal(majal => majal
                .AddMajalEntityFrameworkCoreTests()
                .AddMajalEntityFrameworkCoreTests());

            using var provider = services.BuildServiceProvider();
            var entries = provider.GetServices<ModuleOrderEntry>().Select(e => e.Name).ToList();

            Assert.Equal(["Catalog", "Billing"], entries);
        }

        private ModuleTestDbContext CreateContext(IDataScope<Guid>? scope = null)
        {
            var options = new DbContextOptionsBuilder<ModuleTestDbContext>()
                .UseSqlite(_connection)
                .Options;
            return new ModuleTestDbContext(options, scope);
        }

        private sealed class ModuleTestDbContext(DbContextOptions<ModuleTestDbContext> options, IDataScope<Guid>? scope = null)
            : MajalDbContext(options), IScopedDbContext<Guid>
        {
            public IDataScope<Guid> Scope { get; } = scope ?? DataScope<Guid>.Unrestricted;
            public DbSet<InvoiceEntity> Invoices => Set<InvoiceEntity>();
            public DbSet<SampleEntity> Overridden => Set<SampleEntity>();

            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                base.OnModelCreating(modelBuilder);
                modelBuilder.Entity<InvoiceEntity>();
                modelBuilder.Entity<SampleEntity>();
            }
        }

        private sealed class InMemorySettingsCache : IMajalSettingsCache
        {
            private readonly ConcurrentDictionary<string, object> _entries = new();
            public List<string> InvalidatedKeys { get; } = [];

            public async Task<T> GetOrCreateAsync<T>(string key, Func<CancellationToken, Task<T>> factory, CancellationToken ct)
            {
                if (_entries.TryGetValue(key, out var existing))
                    return (T)existing;

                var value = await factory(ct);
                _entries[key] = value!;
                return value;
            }

            public Task InvalidateAsync(string key, CancellationToken ct)
            {
                InvalidatedKeys.Add(key);
                _entries.TryRemove(key, out _);
                return Task.CompletedTask;
            }
        }
    }
}
