using System.Collections.Concurrent;
using System.ComponentModel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

[assembly: Majal.Module("SettingsTestBilling", Namespace = "Majal.EntityFrameworkCore.Tests.ModuleFixtures.Billing", Schema = "billing")]
[assembly: Majal.Module("SettingsTestOverride", Namespace = "Majal.EntityFrameworkCore.Tests.ModuleFixtures.Overridden", Schema = "from_module")]
[assembly: Majal.DatabaseSchema("from_explicit", Namespace = "Majal.EntityFrameworkCore.Tests.ModuleFixtures.Overridden")]

namespace Majal.EntityFrameworkCore.Tests.ModuleFixtures.Billing
{
    public sealed class BillingSetting : ModuleSettingRecord<Guid?>
    {
        private BillingSetting()
        {
        }

        private BillingSetting(string sectionKey, Guid? scopeKey, string payloadJson)
            : base(sectionKey, scopeKey, payloadJson)
        {
        }

        public static BillingSetting Create(string sectionKey, Guid? scopeKey, string payloadJson) =>
            new(sectionKey, scopeKey, payloadJson);
    }

    public sealed class InvoiceEntity
    {
        public Guid Id { get; set; }
    }

    [SettingSection("payments", SupportsScopeOverride = true)]
    [ImmutableObject(true)]
    public sealed record PaymentSettings(bool OnlineEnabled, int MaxRetries) : ISettingSection<PaymentSettings>
    {
        public static PaymentSettings Default => new(true, 3);

        public PaymentSettings Validated()
        {
            Guard.Against(MaxRetries < 0, "MaxRetries cannot be negative.", "invalid_max_retries");
            return this;
        }
    }

    [SettingSection("wallets")]
    [ImmutableObject(true)]
    public sealed record WalletSettings(bool Enabled) : ISettingSection<WalletSettings>
    {
        public static WalletSettings Default => new(false);
        public WalletSettings Validated() => this;
    }

    public sealed class BillingSettingsStore(DbContext db, IMajalSettingsCache? cache = null)
        : ModuleSettingsStore<BillingSetting, Guid?>(db, "billing", cache)
    {
        protected override BillingSetting CreateEntity(string sectionKey, Guid? scopeKey, string payloadJson) =>
            BillingSetting.Create(sectionKey, scopeKey, payloadJson);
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

namespace Majal.EntityFrameworkCore.Tests.ModuleFixtures.DiCatalog
{
    public sealed record ModuleOrderEntry(string Name);
}

namespace Majal.EntityFrameworkCore.Tests.ModuleFixtures.DiCatalog
{
    [Module("DiCatalog")]
    public static class DiCatalogModule
    {
        public static void ConfigureServices(IServiceCollection services) =>
            services.AddSingleton(new ModuleOrderEntry("Catalog"));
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
        public void ModuleSettingsConvention_MapsSettingsTableColumnsAndUniqueIndex()
        {
            using var db = CreateContext();
            var entity = db.Model.FindEntityType(typeof(BillingSetting))!;

            Assert.Equal("settings", entity.GetTableName());
            Assert.Equal("billing", entity.GetSchema());

            var sectionKey = entity.FindProperty(nameof(BillingSetting.SectionKey))!;
            Assert.Equal(ModuleSettingRecord.MaxSectionKeyLength, sectionKey.GetMaxLength());
            Assert.False(sectionKey.IsNullable);

            var payload = entity.FindProperty(nameof(BillingSetting.PayloadJson))!;
            Assert.Equal("payload", payload.GetColumnName());
            Assert.False(payload.IsNullable);

            var index = entity.GetIndexes().Single(i => i.Properties.Count == 2);
            Assert.True(index.IsUnique);
            Assert.Equal("ix_settings_section_scope", index.GetDatabaseName());
        }

        [Fact]
        public async Task ModuleSettingsStore_HandlesDefaultsGlobalOverridesConcurrencyAndValidation()
        {
            var ct = TestContext.Current.CancellationToken;
            var branchId = Guid.NewGuid();
            using var db = CreateContext();
            await db.Database.EnsureCreatedAsync(ct);

            var store = new BillingSettingsStore(db);

            // Default fallback before any row exists.
            var initial = await store.GetAsync<PaymentSettings>(ct);
            Assert.Equal(PaymentSettings.Default, initial);

            var initialEdit = await store.GetForEditAsync<PaymentSettings>(ct);
            Assert.Equal(0u, initialEdit.Version);
            Assert.False(initialEdit.IsOverridden);

            // Validation rejects negative retries with DomainException directly.
            var ex = await Assert.ThrowsAsync<DomainException>(() =>
                store.SaveAsync(new PaymentSettings(true, -1), ct));
            Assert.Equal("invalid_max_retries", ex.Code);

            // Non-overridable section rejects scope key.
            await Assert.ThrowsAsync<DomainException>(() =>
                store.SaveAsync(new WalletSettings(true), ct, scopeKey: branchId));

            // Save global value.
            await store.SaveAsync(new PaymentSettings(false, 5), ct);
            await db.SaveChangesAsync(ct);

            var global = await store.GetAsync<PaymentSettings>(ct);
            Assert.Equal(new PaymentSettings(false, 5), global);
            // Branch falls back to global.
            Assert.Equal(global, await store.GetAsync<PaymentSettings>(ct, scopeKey: branchId));

            var globalEdit = await store.GetForEditAsync<PaymentSettings>(ct);
            Assert.Equal(0u, globalEdit.Version);

            // Save branch override.
            await store.SaveAsync(new PaymentSettings(true, 2), ct, scopeKey: branchId);
            await db.SaveChangesAsync(ct);

            Assert.Equal(new PaymentSettings(true, 2), await store.GetAsync<PaymentSettings>(ct, scopeKey: branchId));
            Assert.Equal(new PaymentSettings(false, 5), await store.GetAsync<PaymentSettings>(ct));

            var overrideEdit = await store.GetForEditAsync<PaymentSettings>(ct, scopeKey: branchId);
            Assert.True(overrideEdit.IsOverridden);
            Assert.Equal(0u, overrideEdit.Version);

            // Update branch override -> version increments to 1.
            await store.SaveAsync(new PaymentSettings(true, 4), ct, expectedVersion: 0u, scopeKey: branchId);
            await db.SaveChangesAsync(ct);

            var updatedEdit = await store.GetForEditAsync<PaymentSettings>(ct, scopeKey: branchId);
            Assert.Equal(1u, updatedEdit.Version);

            // Mismatched expectedVersion throws DbUpdateConcurrencyException.
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
                store.SaveAsync(new PaymentSettings(false, 9), ct, expectedVersion: 99, scopeKey: branchId));

            // Delete override falls back to global again.
            Assert.True(await store.DeleteScopeOverrideAsync<PaymentSettings>(branchId, ct, expectedVersion: 1u));
            await db.SaveChangesAsync(ct);

            Assert.Equal(new PaymentSettings(false, 5), await store.GetAsync<PaymentSettings>(ct, scopeKey: branchId));
        }

        [Fact]
        public async Task ModuleSettingsStore_InvalidatesCacheAfterCommit_AndNotOnRollback()
        {
            var ct = TestContext.Current.CancellationToken;
            var cache = new InMemorySettingsCache();
            using var db = CreateContext();
            await db.Database.EnsureCreatedAsync(ct);

            var store = new BillingSettingsStore(db, cache);

            // Populate cache with default.
            var cachedDefault = await store.GetAsync<PaymentSettings>(ct);
            Assert.True(cachedDefault.OnlineEnabled);

            // Rollback must not invalidate the cached entry.
            await using (var tx = await db.Database.BeginTransactionAsync(ct))
            {
                await store.SaveAsync(new PaymentSettings(false, 1), ct);
                await db.SaveChangesAsync(ct);
                await tx.RollbackAsync(ct);
            }

            Assert.Empty(cache.InvalidatedKeys);
            Assert.True((await store.GetAsync<PaymentSettings>(ct)).OnlineEnabled);

            // Committed save invalidates cache after commit.
            db.ChangeTracker.Clear();
            await store.SaveAsync(new PaymentSettings(false, 7), ct);
            await db.SaveChangesAsync(ct);

            Assert.Contains("billing:payments:global", cache.InvalidatedKeys);
            Assert.Equal(new PaymentSettings(false, 7), await store.GetAsync<PaymentSettings>(ct));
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

        private ModuleTestDbContext CreateContext()
        {
            var options = new DbContextOptionsBuilder<ModuleTestDbContext>()
                .UseSqlite(_connection)
                .Options;
            return new ModuleTestDbContext(options);
        }

        private sealed class ModuleTestDbContext(DbContextOptions<ModuleTestDbContext> options) : MajalDbContext(options)
        {
            public DbSet<BillingSetting> BillingSettings => Set<BillingSetting>();
            public DbSet<InvoiceEntity> Invoices => Set<InvoiceEntity>();
            public DbSet<SampleEntity> Overridden => Set<SampleEntity>();

            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                base.OnModelCreating(modelBuilder);
                modelBuilder.Entity<BillingSetting>();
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
