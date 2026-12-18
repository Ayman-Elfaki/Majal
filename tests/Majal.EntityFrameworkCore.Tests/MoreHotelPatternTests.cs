using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Majal.EntityFrameworkCore.Tests;

public enum ParcelSize
{
    Small,
    ExtraLarge,
}

[StoredAsNumber]
public enum ParcelPriority
{
    Low,
    High,
}

[Flags]
public enum ParcelHandling
{
    None = 0,
    Fragile = 1,
    KeepUpright = 2,
}

public enum ParcelColor
{
    Red,
    Green,
}

[Entity]
public sealed partial class Parcel
{
    public ParcelSize Size { get; private set; }

    public ParcelSize? PreviousSize { get; private set; }

    public ParcelPriority Priority { get; private set; }

    public ParcelHandling Handling { get; private set; }

    [StoredAsNumber]
    public ParcelColor Color { get; private set; }

    public ParcelColor Wrapping { get; private set; }

    public static Parcel Create(ParcelSize size) => new() { Size = size, Handling = ParcelHandling.Fragile | ParcelHandling.KeepUpright };
}

[Entity, SoftDeletable]
public sealed partial class Locker
{
    public const int MaxCodeLength = 12;

    public string Code { get; private set; } = string.Empty;

    public string Serial { get; private set; } = string.Empty;

    public string Site { get; private set; } = string.Empty;

    public static Locker Create(string code, string serial = "", string site = "") =>
        new() { Code = code, Serial = serial == "" ? Guid.NewGuid().ToString() : serial, Site = site == "" ? Guid.NewGuid().ToString() : site };
}

[Entity]
public sealed partial class Courier
{
    [Searchable] public string Name { get; private set; } = string.Empty;

    [Searchable] public string? Email { get; private set; }

    public string Notes { get; private set; } = string.Empty;

    public bool Active { get; private set; }

    public static Courier Create(string name, string? email = null, string notes = "", bool active = true) =>
        new() { Name = name, Email = email, Notes = notes, Active = active };
}

public sealed class ParcelContext(DbContextOptions<ParcelContext> options) : MajalDbContext(options)
{
    public DbSet<Parcel> Parcels => Set<Parcel>();

    public DbSet<Locker> Lockers => Set<Locker>();

    public DbSet<Courier> Couriers => Set<Courier>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Parcel>().Property(p => p.Wrapping).HasConversion<int>();
        modelBuilder.Entity<Locker>(locker =>
        {
            locker.HasIndex(l => l.Code).IsUnique();
            locker.HasIndex(l => l.Serial).IsUnique().IncludeDeleted();
            locker.HasIndex(l => l.Site).IsUnique().HasFilter("\"Site\" <> ''");
        });
    }
}

public sealed class MoreHotelPatternTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public MoreHotelPatternTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    private ParcelContext Parcels()
    {
        var db = new ParcelContext(new DbContextOptionsBuilder<ParcelContext>().UseSqlite(_connection).Options);
        db.Database.EnsureCreated();
        return db;
    }

    // Enums stored as names

    [Fact]
    public void Enums_AreStoredAsNames_AsWideAsTheLongestName()
    {
        using var db = Parcels();
        var size = db.Model.FindEntityType(typeof(Parcel))!.FindProperty(nameof(Parcel.Size))!;

        Assert.Equal(typeof(string), size.GetTypeMapping().Converter?.ProviderClrType);
        Assert.Equal("ExtraLarge".Length, size.GetMaxLength());
    }

    [Fact]
    public void Enums_RoundTripAsNames_IncludingNullable()
    {
        using (var db = Parcels())
        {
            db.Parcels.Add(Parcel.Create(ParcelSize.ExtraLarge));
            db.SaveChanges();
        }

        using var read = Parcels();
        var stored = read.Database.SqlQueryRaw<string>("SELECT \"Size\" AS \"Value\" FROM \"Parcels\"").Single();
        Assert.Equal("ExtraLarge", stored);
        var parcel = read.Parcels.Single();
        Assert.Equal(ParcelSize.ExtraLarge, parcel.Size);
        Assert.Null(parcel.PreviousSize);
        Assert.Equal(ParcelHandling.Fragile | ParcelHandling.KeepUpright, parcel.Handling);
    }

    [Theory]
    [InlineData(nameof(Parcel.Priority))] // [StoredAsNumber] on the enum
    [InlineData(nameof(Parcel.Color))] // [StoredAsNumber] on the property
    [InlineData(nameof(Parcel.Handling))] // [Flags]
    [InlineData(nameof(Parcel.Wrapping))] // explicit HasConversion<int>()
    public void Enums_StayNumbers_WhenOptedOut(string name)
    {
        using var db = Parcels();
        var property = db.Model.FindEntityType(typeof(Parcel))!.FindProperty(name)!;

        Assert.NotEqual(typeof(string), property.GetTypeMapping().Converter?.ProviderClrType);
        Assert.Null(property.GetMaxLength());
    }

    // Unique indexes of soft-deletable entities

    [Fact]
    public void UniqueIndexes_OfSoftDeletables_LeaveOutDeletedRows()
    {
        using var db = Parcels();
        var indexes = db.Model.FindEntityType(typeof(Locker))!.GetIndexes()
            .ToDictionary(i => i.Properties.Single().Name, i => i.GetFilter());

        Assert.Equal("\"DeletedAt\" IS NULL", indexes[nameof(Locker.Code)]);
        Assert.Null(indexes[nameof(Locker.Serial)]); // IncludeDeleted()
        Assert.Equal("\"Site\" <> ''", indexes[nameof(Locker.Site)]); // its own filter wins
    }

    [Fact]
    public void ADeletedRow_FreesItsUniqueValue_UnlessTheIndexIncludesDeleted()
    {
        using (var db = Parcels())
        {
            var first = Locker.Create("A1", serial: "S1");
            db.Lockers.Add(first);
            db.SaveChanges();
            db.Lockers.Remove(first);
            db.SaveChanges();
        }

        using (var db = Parcels())
        {
            db.Lockers.Add(Locker.Create("A1"));
            db.SaveChanges();
        }

        using var again = Parcels();
        again.Lockers.Add(Locker.Create("B2", serial: "S1"));
        Assert.Throws<DbUpdateException>(() => again.SaveChanges());
    }

    // Declared string lengths

    [Fact]
    public void StringProperties_TakeTheLengthTheirTypeDeclares()
    {
        using var db = Parcels();
        var locker = db.Model.FindEntityType(typeof(Locker))!;

        Assert.Equal(Locker.MaxCodeLength, locker.FindProperty(nameof(Locker.Code))!.GetMaxLength());
        Assert.Null(locker.FindProperty(nameof(Locker.Serial))!.GetMaxLength());
    }

    // Search

    private ParcelContext SeedCouriers()
    {
        var db = Parcels();
        db.Couriers.AddRange(
            Courier.Create("Sara Ali", "sara@example.com"),
            Courier.Create("Omar 50% off", null, notes: "sara"),
            Courier.Create("Lina", "lina_k@example.com", active: false));
        db.SaveChanges();
        return db;
    }

    [Theory]
    [InlineData("sara", new[] { "Sara Ali" })] // name, any case; Notes is not searchable
    [InlineData("EXAMPLE.com", new[] { "Lina", "Sara Ali" })] // email
    [InlineData("50%", new[] { "Omar 50% off" })] // wildcards are literal
    [InlineData("a_k", new[] { "Lina" })]
    [InlineData("  ", new[] { "Lina", "Omar 50% off", "Sara Ali" })] // blank: no filter
    [InlineData(null, new[] { "Lina", "Omar 50% off", "Sara Ali" })]
    public void Search_LooksInTheSearchableProperties(string? term, string[] expected)
    {
        using var db = SeedCouriers();

        var names = db.Couriers.Search(term).Select(c => c.Name).OrderBy(n => n).ToList();

        Assert.Equal(expected, names);
    }

    [Fact]
    public void Search_Refuses_AnEntityWithoutSearchableProperties()
    {
        using var db = Parcels();

        Assert.Throws<InvalidOperationException>(() => db.Lockers.Search("x"));
    }

    [Fact]
    public void WhereIf_FiltersOnlyWhenAsked()
    {
        using var db = SeedCouriers();

        Assert.Equal(3, db.Couriers.WhereIf(false, c => c.Active).Count());
        Assert.Equal(2, db.Couriers.WhereIf(true, c => c.Active).Count());
    }
}

public sealed class ReadOnlyContextTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public ReadOnlyContextTests()
    {
        _connection.Open();
        using var setup = new ParcelContext(new DbContextOptionsBuilder<ParcelContext>().UseSqlite(_connection).Options);
        setup.Database.EnsureCreated();
        setup.Couriers.Add(Courier.Create("Sara"));
        setup.SaveChanges();
    }

    public void Dispose() => _connection.Dispose();

    private Microsoft.Extensions.DependencyInjection.ServiceProvider Services(string? method)
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        Microsoft.Extensions.DependencyInjection.EntityFrameworkServiceCollectionExtensions.AddDbContext<ParcelContext>(
            services, o => o.UseSqlite(_connection));
        services.AddMajal(m => m.AddReadOnlyRequests());
        var provider = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
        if (method is not null)
        {
            var accessor = (Microsoft.AspNetCore.Http.IHttpContextAccessor)provider.GetService(typeof(Microsoft.AspNetCore.Http.IHttpContextAccessor))!;
            accessor.HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { Request = { Method = method } };
        }

        return provider;
    }

    private static ParcelContext Resolve(IServiceProvider root) =>
        (ParcelContext)Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .CreateScope(root).ServiceProvider.GetService(typeof(ParcelContext))!;

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    [InlineData("OPTIONS")]
    public void AReadingRequest_GetsAReadOnlyContext_ThatDoesNotTrackOrSave(string method)
    {
        using var services = Services(method);
        var db = Resolve(services);

        Assert.True(db.IsReadOnly);
        var courier = db.Couriers.Single();
        Assert.Equal(EntityState.Detached, db.Entry(courier).State);
        db.Couriers.Add(Courier.Create("Omar"));
        Assert.Throws<MajalReadOnlyException>(() => db.SaveChanges());
    }

    [Theory]
    [InlineData("POST")]
    [InlineData(null)] // outside a request, such as a background job
    public void OtherWork_GetsAWritableContext(string? method)
    {
        using var services = Services(method);
        var db = Resolve(services);

        Assert.False(db.IsReadOnly);
        db.Couriers.Add(Courier.Create("Omar"));
        db.SaveChanges();
        Assert.Equal(EntityState.Unchanged, db.Entry(db.Couriers.First()).State);
    }

    [Fact]
    public void IsReadOnly_CanBeTurnedOffForOneContext()
    {
        using var services = Services("GET");
        var db = Resolve(services);

        db.IsReadOnly = false;
        db.Couriers.Add(Courier.Create("Omar"));
        db.SaveChanges();

        Assert.Equal(QueryTrackingBehavior.TrackAll, db.ChangeTracker.QueryTrackingBehavior);
    }

    private sealed class ConfiguredContext : MajalDbContext
    {
        private readonly string _prefix;

        public ConfiguredContext(DbContextOptions<ConfiguredContext> options) : base(options)
        {
            _prefix = "parcel_";
        }

        public string? PrefixSeenByTheModel { get; private set; }

        public DbSet<Courier> Couriers => Set<Courier>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            PrefixSeenByTheModel = _prefix;
            modelBuilder.Entity<Courier>().ToTable(_prefix + "couriers");
        }
    }

    [Fact]
    public void AReadOnlyContext_IsConfiguredAfterItsOwnConstructorRuns()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        Microsoft.Extensions.DependencyInjection.EntityFrameworkServiceCollectionExtensions.AddDbContext<ConfiguredContext>(
            services, o => o.UseSqlite(_connection).ReplaceService<Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory, FreshModels>());
        services.AddMajal(m => m.AddReadOnlyRequests());
        using var provider = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
        var accessor = (Microsoft.AspNetCore.Http.IHttpContextAccessor)provider.GetService(typeof(Microsoft.AspNetCore.Http.IHttpContextAccessor))!;
        accessor.HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { Request = { Method = "GET" } };

        var db = (ConfiguredContext)Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .CreateScope(provider).ServiceProvider.GetService(typeof(ConfiguredContext))!;

        Assert.True(db.IsReadOnly);
        Assert.Equal("parcel_couriers", db.Model.FindEntityType(typeof(Courier))!.GetTableName());
        Assert.Equal(QueryTrackingBehavior.NoTracking, db.ChangeTracker.QueryTrackingBehavior);
    }

    private sealed class FreshModels : Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => new object();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APooledContext_FirstLeasedForAGet_StillTracksAndSavesForPosts(bool setServices)
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        Microsoft.Extensions.DependencyInjection.EntityFrameworkServiceCollectionExtensions.AddDbContextPool<ParcelContext>(
            services, o => o.UseSqlite(_connection).AddMajalInterceptors());
        services.AddMajal(m => m.AddReadOnlyRequests());
        using var provider = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
        var accessor = (Microsoft.AspNetCore.Http.IHttpContextAccessor)provider.GetService(typeof(Microsoft.AspNetCore.Http.IHttpContextAccessor))!;

        ParcelContext Lease(string method, out IDisposable scope)
        {
            accessor.HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { Request = { Method = method } };
            var created = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(provider);
            scope = created;
            var db = (ParcelContext)created.ServiceProvider.GetService(typeof(ParcelContext))!;
            if (setServices) db.Services = created.ServiceProvider;
            return db;
        }

        var get = Lease("GET", out var getScope);
        Assert.Equal(setServices, get.IsReadOnly);
        getScope.Dispose();

        for (var lease = 0; lease < 2; lease++)
        {
            var post = Lease("POST", out var postScope);
            Assert.False(post.IsReadOnly);
            Assert.Equal(QueryTrackingBehavior.TrackAll, post.ChangeTracker.QueryTrackingBehavior);
            var courier = post.Couriers.First();
            Assert.Equal(EntityState.Unchanged, post.Entry(courier).State);
            post.Couriers.Add(Courier.Create($"Omar {lease}"));
            post.SaveChanges();
            postScope.Dispose();
        }
    }

    [Fact]
    public void AContextWithoutAHint_IsWritable()
    {
        using var db = new ParcelContext(new DbContextOptionsBuilder<ParcelContext>().UseSqlite(_connection).Options);

        Assert.False(db.IsReadOnly);
        db.IsReadOnly = true;
        Assert.Throws<MajalReadOnlyException>(() => db.SaveChanges());
    }
}

[Entity, ScopeRoot, SoftDeletable]
public sealed partial class Depot
{
    public string Name { get; private set; } = string.Empty;

    public static Depot Create(string name) => new() { Name = name };

    public void Rename(string name) => Name = name;
}

[Entity]
public sealed partial class Van
{
    [ScopeKey] public Guid DepotId { get; private set; }

    public static Van At(Guid depot) => new() { DepotId = depot };
}

public sealed class DepotContext(DbContextOptions<DepotContext> options, IDataScope<Guid> scope)
    : MajalDbContext(options), IScopedDbContext<Guid>
{
    public DbSet<Depot> Depots => Set<Depot>();

    public DbSet<Van> Vans => Set<Van>();

    public IDataScope<Guid> Scope { get; } = scope;
}

public sealed class ScopeRootTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<DepotContext> _options;
    private readonly Guid _north;
    private readonly Guid _south;

    public ScopeRootTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<DepotContext>().UseSqlite(_connection).Options;
        using var setup = Context(DataScope<Guid>.Unrestricted);
        setup.Database.EnsureCreated();
        var north = Depot.Create("North");
        var south = Depot.Create("South");
        setup.Depots.AddRange(north, south);
        setup.Vans.AddRange(Van.At(north.Id), Van.At(south.Id));
        setup.SaveChanges();
        (_north, _south) = (north.Id, south.Id);
    }

    public void Dispose() => _connection.Dispose();

    private DepotContext Context(IDataScope<Guid> scope) => new(_options, scope);

    [Fact]
    public void ARestrictedScope_SeesOnlyItsOwnRoots()
    {
        using var north = Context(DataScope<Guid>.To(_north));
        using var everyone = Context(DataScope<Guid>.Unrestricted);

        Assert.Equal(["North"], north.Depots.Select(d => d.Name).ToList());
        Assert.Equal(2, everyone.Depots.Count());
        Assert.Single(north.Vans);
    }

    [Fact]
    public void ARestrictedScope_ChangesOnlyItsOwnRoot_AndAddsNone()
    {
        using var north = Context(DataScope<Guid>.To(_north));
        north.Depots.Single().Rename("North Yard");
        north.SaveChanges();

        north.Depots.Add(Depot.Create("East"));
        Assert.Throws<ScopeViolationException>(() => north.SaveChanges());
    }

    [Fact]
    public async Task AllVisibleAsync_ChecksEveryIdIsVisible()
    {
        await using var north = Context(DataScope<Guid>.To(_north));
        await using var everyone = Context(DataScope<Guid>.Unrestricted);

        Assert.True(await north.Depots.AllVisibleAsync([_north, _north], TestContext.Current.CancellationToken));
        Assert.True(await north.Depots.AllVisibleAsync(Array.Empty<Guid>(), TestContext.Current.CancellationToken));
        Assert.False(await north.Depots.AllVisibleAsync([_north, _south], TestContext.Current.CancellationToken));
        Assert.True(await everyone.Depots.AllVisibleAsync([_north, _south], TestContext.Current.CancellationToken));
        Assert.False(await everyone.Depots.AllVisibleAsync([_north, Guid.NewGuid()], TestContext.Current.CancellationToken));

        everyone.Depots.Remove(everyone.Depots.Single(d => d.Id == _south));
        await everyone.SaveChangesAsync(TestContext.Current.CancellationToken);
        Assert.False(await everyone.Depots.AllVisibleAsync([_south], TestContext.Current.CancellationToken)); // soft-deleted
    }
}

[Entity]
public sealed partial class Gateway
{
    public string Name { get; private set; } = string.Empty;

    [Protected] public string ApiKey { get; private set; } = string.Empty;

    [Protected(Purpose = "gateway-webhook")] public string? WebhookSecret { get; private set; }

    public static Gateway Create(string name, string apiKey, string? webhookSecret) =>
        new() { Name = name, ApiKey = apiKey, WebhookSecret = webhookSecret };
}

public sealed class GatewayContext(DbContextOptions<GatewayContext> options) : MajalDbContext(options)
{
    public DbSet<Gateway> Gateways => Set<Gateway>();
}

public sealed class ProtectedColumnTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly Microsoft.AspNetCore.DataProtection.IDataProtectionProvider _protection =
        new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider();

    public ProtectedColumnTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    private Microsoft.Extensions.DependencyInjection.ServiceProvider Services()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        Microsoft.Extensions.DependencyInjection.EntityFrameworkServiceCollectionExtensions.AddDbContext<GatewayContext>(
            services, o => o.UseSqlite(_connection));
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services, _protection);
        services.AddMajal(m => m.AddDataProtection());
        return Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
    }

    private static GatewayContext Resolve(IServiceProvider root) =>
        (GatewayContext)Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .CreateScope(root).ServiceProvider.GetService(typeof(GatewayContext))!;

    [Fact]
    public void ProtectedProperties_AreStoredEncrypted_AndReadAsPlainText()
    {
        using var services = Services();
        using (var db = Resolve(services))
        {
            db.Database.EnsureCreated();
            db.Gateways.Add(Gateway.Create("Pay", "sk_live_123", "whsec_456"));
            db.SaveChanges();
        }

        using var read = Resolve(services);
        var stored = read.Database.SqlQueryRaw<string>("SELECT \"ApiKey\" AS \"Value\" FROM \"Gateways\"").Single();
        var storedSecret = read.Database.SqlQueryRaw<string>("SELECT \"WebhookSecret\" AS \"Value\" FROM \"Gateways\"").Single();
        Assert.DoesNotContain("sk_live_123", stored);

        var gateway = read.Gateways.Single();
        Assert.Equal("sk_live_123", gateway.ApiKey);
        Assert.Equal("whsec_456", gateway.WebhookSecret);

        // Each property has its own purpose, so one ciphertext doesn't open as the other.
        Assert.Equal("sk_live_123", Unprotect(stored, "Gateway.ApiKey"));
        Assert.Equal("whsec_456", Unprotect(storedSecret, "gateway-webhook"));
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => Unprotect(stored, "gateway-webhook"));
    }

    [Fact]
    public void AProtectedProperty_WithoutDataProtection_FailsAtModelBuilding()
    {
        var collection = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        Microsoft.Extensions.DependencyInjection.EntityFrameworkServiceCollectionExtensions.AddDbContext<GatewayContext>(
            collection,
            o => o.UseSqlite(_connection)
                .ReplaceService<Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory, NoModelCache>());
        collection.AddMajal(m => m.AddDataProtection());
        using var services = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(collection);
        using var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(services);
        var db = (GatewayContext)scope.ServiceProvider.GetService(typeof(GatewayContext))!;

        var error = Assert.Throws<InvalidOperationException>(() => db.Model);
        Assert.Contains("IDataProtectionProvider", error.Message);
    }

    private string Unprotect(string stored, string purpose) =>
        Microsoft.AspNetCore.DataProtection.DataProtectionCommonExtensions.Unprotect(
            Microsoft.AspNetCore.DataProtection.DataProtectionCommonExtensions.CreateProtector(_protection, MajalDataProtection.RootPurpose, purpose),
            stored);

    // A model of its own, so this context isn't handed the model the other tests built with a provider.
    private sealed class NoModelCache : Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => new object();
    }
}

public sealed class ContextGuardTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public ContextGuardTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    private readonly List<string> _warnings = [];

    private Microsoft.Extensions.DependencyInjection.ServiceProvider Services(MajalContextGuardMode mode, bool factory = false)
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<Microsoft.Extensions.Logging.ILoggerFactory>(
            services, new RecordingLoggers(_warnings));
        if (factory)
            Microsoft.Extensions.DependencyInjection.EntityFrameworkServiceCollectionExtensions.AddDbContextFactory<ParcelContext>(
                services, o => o.UseSqlite(_connection));
        else
            Microsoft.Extensions.DependencyInjection.EntityFrameworkServiceCollectionExtensions.AddDbContext<ParcelContext>(
                services, o => o.UseSqlite(_connection));
        services.AddMajal(m => m.AddContextGuard(mode));
        return Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
    }

    private static T Get<T>(IServiceProvider services) => (T)services.GetService(typeof(T))!;

    [Fact]
    public void TheScopesContext_ResolvedTwice_IsOneContext()
    {
        using var services = Services(MajalContextGuardMode.Throw);
        using var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(services);

        Assert.Same(Get<ParcelContext>(scope.ServiceProvider), Get<ParcelContext>(scope.ServiceProvider));
    }

    [Fact]
    public void ASecondContextInOneScope_IsRefused_InThrowMode()
    {
        using var services = Services(MajalContextGuardMode.Throw);
        using var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(services);
        _ = Get<ParcelContext>(scope.ServiceProvider);

        var error = Assert.Throws<InvalidOperationException>(() =>
            new ParcelContext(Get<DbContextOptions<ParcelContext>>(scope.ServiceProvider)));
        Assert.Contains("second ParcelContext", error.Message);
    }

    [Fact]
    public void EachScope_GetsItsOwnContext()
    {
        using var services = Services(MajalContextGuardMode.Throw);
        using var first = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(services);
        using var second = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(services);

        Assert.NotSame(Get<ParcelContext>(first.ServiceProvider), Get<ParcelContext>(second.ServiceProvider));
    }

    [Fact]
    public void ASecondContext_IsOnlyLogged_InWarnMode()
    {
        using var services = Services(MajalContextGuardMode.Warn);
        using var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(services);
        _ = Get<ParcelContext>(scope.ServiceProvider);

        using var second = new ParcelContext(Get<DbContextOptions<ParcelContext>>(scope.ServiceProvider));

        Assert.Contains(_warnings, w => w.Contains("second ParcelContext", StringComparison.Ordinal));
    }

    private sealed class RecordingLoggers(List<string> warnings) : Microsoft.Extensions.Logging.ILoggerFactory, Microsoft.Extensions.Logging.ILogger
    {
        public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => this;
        public void AddProvider(Microsoft.Extensions.Logging.ILoggerProvider provider) { }
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == Microsoft.Extensions.Logging.LogLevel.Warning) warnings.Add(formatter(state, exception));
        }
    }

    [Fact]
    public void ContextsFromASingletonFactory_AreNotCounted()
    {
        using var services = Services(MajalContextGuardMode.Throw, factory: true);
        var factory = Get<IDbContextFactory<ParcelContext>>(services);

        using var first = factory.CreateDbContext();
        using var second = factory.CreateDbContext();
        Assert.NotSame(first, second);
    }
}
