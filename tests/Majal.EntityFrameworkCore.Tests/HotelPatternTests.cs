using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Majal.EntityFrameworkCore.Tests;

public enum ShipmentStatus
{
    Packed,
    Shipped,
    Delivered,
}

[Entity, Aggregate, Timeline]
public sealed partial class Shipment
{
    public string Destination { get; private set; } = string.Empty;

    public List<string> Labels { get; private set; } = [];

    public ShipmentStatus Status { get; private set; }

    public static Shipment Pack(string destination, DateTimeOffset at)
    {
        var shipment = new Shipment { Destination = destination };
        shipment.Log(at, "packed");
        return shipment;
    }

    public void Ship(DateTimeOffset at, string carrier)
    {
        Status = ShipmentStatus.Shipped;
        Log(at, "shipped", actor: carrier);
    }

    public void Redirect(string destination) => Destination = destination;
}

public sealed class ShipmentContext(DbContextOptions<ShipmentContext> options) : MajalDbContext(options)
{
    public DbSet<Shipment> Shipments => Set<Shipment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Shipment>().Property(s => s.Labels).HasJsonConversion();
}

public sealed class SavingContexts
{
    public List<DbContext> Seen { get; } = [];
}

// Handed the saving context, so it never changes another instance of it.
public sealed class RestockInSavingContext : IDomainEventReaction<StockRanLow, InventoryContext>
{
    public Task ReactAsync(StockRanLow low, InventoryContext db, CancellationToken cancellationToken)
    {
        db.Restocks.Add(RestockRequest.For(low.Product));
        return Task.CompletedTask;
    }
}

// Registered for a base type of the context, so it runs for every Majal context.
public sealed class RecordSavingContext(SavingContexts seen) : IDomainEventReaction<StockRanLow, MajalDbContext>
{
    public Task ReactAsync(StockRanLow low, MajalDbContext db, CancellationToken cancellationToken)
    {
        seen.Seen.Add(db);
        return Task.CompletedTask;
    }
}

public sealed class HotelPatternTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid North = Guid.CreateVersion7();
    private static readonly Guid South = Guid.CreateVersion7();

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<ShipmentContext> _options;

    public HotelPatternTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<ShipmentContext>().UseSqlite(_connection).Options;
        using var setup = Shipments();
        setup.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    private ShipmentContext Shipments() => new(_options);

    private Guid Seed(string destination = "Riyadh")
    {
        using var db = Shipments();
        var shipment = Shipment.Pack(destination, Start);
        db.Shipments.Add(shipment);
        db.SaveChanges();
        return shipment.Id;
    }

    // Reaction registration

    [Fact]
    public void GeneratedRegistration_AddsEveryReactionOfTheProject_Once()
    {
        var services = new ServiceCollection()
            .AddMajalEntityFrameworkCoreTestsDomainEventReactions()
            .AddMajalEntityFrameworkCoreTestsDomainEventReactions();

        var orderPlaced = services.Where(d => d.ServiceType == typeof(IDomainEventReaction<OrderPlaced>))
            .Select(d => d.ImplementationType)
            .ToList();

        Assert.Contains(typeof(ReserveStock), orderPlaced);
        Assert.Contains(typeof(CountingReaction), orderPlaced);
        Assert.Equal(orderPlaced.Count, orderPlaced.Distinct().Count());
        Assert.Contains(services, d => d.ServiceType == typeof(IDomainEventReaction<StockRanLow>) &&
                                       d.ImplementationType == typeof(RequestRestock) &&
                                       d.Lifetime == ServiceLifetime.Scoped);
    }

    [Fact]
    public async Task ContextReactions_ChangeTheContextBeingSaved_EvenOneCreatedWithNew()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        await using var services = new ServiceCollection()
            .AddSingleton<SavingContexts>()
            .AddScoped<IDomainEventReaction<StockRanLow, InventoryContext>, RestockInSavingContext>()
            .AddScoped<IDomainEventReaction<StockRanLow, MajalDbContext>, RecordSavingContext>()
            .BuildServiceProvider();
        var options = new DbContextOptionsBuilder<InventoryContext>()
            .UseSqlite(connection)
            .UseApplicationServiceProvider(services)
            .Options;

        await using (var setup = new InventoryContext(options))
        {
            await setup.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
            setup.Stock.Add(StockItem.Of("Tea", 3));
            await setup.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using (var db = new InventoryContext(options))
        {
            var tea = await db.Stock.SingleAsync(TestContext.Current.CancellationToken);
            tea.Take(2);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);

            Assert.Same(db, Assert.Single(services.GetRequiredService<SavingContexts>().Seen));
        }

        await using var check = new InventoryContext(options);
        Assert.Equal("Tea", (await check.Restocks.SingleAsync(TestContext.Current.CancellationToken)).Product);
    }

    [Fact]
    public void GeneratedRegistration_AddsContextReactions()
    {
        var services = new ServiceCollection().AddMajalEntityFrameworkCoreTestsDomainEventReactions();

        Assert.Contains(services, d => d.ServiceType == typeof(IDomainEventReaction<StockRanLow, InventoryContext>) &&
                                       d.ImplementationType == typeof(RestockInSavingContext));
        Assert.Contains(services, d => d.ServiceType == typeof(IDomainEventReaction<StockRanLow, MajalDbContext>) &&
                                       d.ImplementationType == typeof(RecordSavingContext));
    }

    // AssertVersion

    [Fact]
    public void AssertVersion_RefusesAStaleVersion()
    {
        var id = Seed();
        using (var first = Shipments())
        {
            first.Shipments.Single(s => s.Id == id).Redirect("Jeddah");
            first.SaveChanges(); // now at version 1
        }

        using var stale = Shipments();
        var shipment = stale.Shipments.Single(s => s.Id == id);

        Assert.Throws<DbUpdateConcurrencyException>(() => stale.AssertVersion(shipment, expectedVersion: 0));
    }

    [Fact]
    public void AssertVersion_LetsTheCurrentVersionSave_AndIgnoresNull()
    {
        var id = Seed();
        using var db = Shipments();
        var shipment = db.Shipments.Single(s => s.Id == id);

        db.AssertVersion(shipment, expectedVersion: null);
        db.AssertVersion(shipment, expectedVersion: 0);
        shipment.Redirect("Dammam");
        db.SaveChanges();

        Assert.Equal(1u, shipment.Version);
    }

    [Fact]
    public void AssertVersion_MakesTheSaveFail_WhenAnotherWriterWinsInBetween()
    {
        var id = Seed();
        using var db = Shipments();
        var shipment = db.Shipments.Single(s => s.Id == id);
        db.AssertVersion(shipment, expectedVersion: 0);

        using (var other = Shipments())
        {
            other.Shipments.Single(s => s.Id == id).Redirect("Abha");
            other.SaveChanges();
        }

        shipment.Redirect("Dammam");
        Assert.Throws<DbUpdateConcurrencyException>(() => db.SaveChanges());
    }

    // Timeline and JSON columns

    [Fact]
    public void Timeline_IsStoredAsJson_AndAppendsAreSaved()
    {
        var id = Seed();
        using (var db = Shipments())
        {
            db.Shipments.Single(s => s.Id == id).Ship(Start.AddHours(2), "Aramex");
            db.SaveChanges();
        }

        using var read = Shipments();
        var timeline = read.Shipments.Single(s => s.Id == id).Timeline;

        Assert.Equal(
            [new TimelineEntry(Start, "packed"), new TimelineEntry(Start.AddHours(2), "shipped", actor: "Aramex")],
            timeline);
        Assert.Equal(typeof(string), read.Model.FindEntityType(typeof(Shipment))!
            .FindProperty(nameof(Shipment.Timeline))!.GetValueConverter()!.ProviderClrType);
    }

    [Fact]
    public void JsonConversion_NoticesChangesMadeInPlace()
    {
        var id = Seed();
        using (var db = Shipments())
        {
            db.Shipments.Single(s => s.Id == id).Labels.Add("fragile");
            db.SaveChanges();
        }

        using var read = Shipments();
        Assert.Equal(["fragile"], read.Shipments.Single(s => s.Id == id).Labels);
    }

    // LIKE patterns

    [Fact]
    public void LikePattern_MatchesWildcardsLiterally()
    {
        Seed("100% Riyadh");
        Seed("1000 Riyadh");
        Seed("a_b");
        Seed("axb");
        using var db = Shipments();

        var percent = db.Shipments.Where(s => EF.Functions.Like(s.Destination, LikePattern.Contains("0%"), LikePattern.Escape))
            .Select(s => s.Destination).ToList();
        var underscore = db.Shipments.Where(s => EF.Functions.Like(s.Destination, LikePattern.StartsWith("a_"), LikePattern.Escape))
            .Select(s => s.Destination).ToList();

        Assert.Equal(["100% Riyadh"], percent);
        Assert.Equal(["a_b"], underscore);
    }

    // After commit

    [Fact]
    public void AfterCommit_RunsAfterTheSave_AndOnlyOnce()
    {
        using var db = Shipments();
        var runs = new List<int>();
        db.Shipments.Add(Shipment.Pack("Riyadh", Start));
        db.AfterCommit(() => runs.Add(db.Shipments.AsNoTracking().Count()));

        Assert.Empty(runs);
        db.SaveChanges();
        db.SaveChanges();

        Assert.Equal([1], runs);
    }

    [Fact]
    public async Task AfterCommit_WaitsForTheExplicitTransaction()
    {
        await using var db = Shipments();
        var ran = false;
        await using var transaction = await db.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        db.Shipments.Add(Shipment.Pack("Riyadh", Start));
        db.AfterCommit(_ =>
        {
            ran = true;
            return Task.CompletedTask;
        });

        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        Assert.False(ran);

        await transaction.CommitAsync(TestContext.Current.CancellationToken);
        Assert.True(ran);
    }

    [Fact]
    public void AfterCommit_IsDroppedOnRollback_AndOnAFailedSave()
    {
        var ran = 0;
        using (var db = Shipments())
        {
            using var transaction = db.Database.BeginTransaction();
            db.Shipments.Add(Shipment.Pack("Riyadh", Start));
            db.AfterCommit(() => ran++);
            db.SaveChanges();
            transaction.Rollback();
        }

        var id = Seed();
        using (var db = Shipments())
        {
            db.AfterCommit(() => ran++);
            var duplicate = db.Shipments.AsNoTracking().Single(s => s.Id == id);
            db.Shipments.Add(duplicate); // same key: the insert fails
            Assert.ThrowsAny<DbUpdateException>(() => db.SaveChanges());
            db.ChangeTracker.Clear();

            db.Shipments.Add(Shipment.Pack("Jeddah", Start));
            db.SaveChanges();
        }

        Assert.Equal(0, ran);
    }

    [Fact]
    public void AfterCommit_AFailingActionDoesNotFailTheSave_OrStopTheOthers()
    {
        using var db = Shipments();
        var ran = false;
        db.Shipments.Add(Shipment.Pack("Riyadh", Start));
        db.AfterCommit(() => throw new InvalidOperationException("mail server down"));
        db.AfterCommit(() => ran = true);

        db.SaveChanges();

        Assert.True(ran);
        using var read = Shipments();
        Assert.Equal(1, read.Shipments.Count());
    }

    [Fact]
    public void AfterCommit_DoesNotCarryOverToTheNextLeaseOfAPooledContext()
    {
        // Pooled contexts get the interceptors in the pool's options (OnConfiguring can't change them).
        var options = new DbContextOptionsBuilder<ShipmentContext>().UseSqlite(_connection);
        options.AddMajalInterceptors();
        var factory = new PooledDbContextFactory<ShipmentContext>(options.Options);
        var ran = false;
        using (var first = factory.CreateDbContext())
        {
            first.AfterCommit(() => ran = true); // never saved
        }

        using (var second = factory.CreateDbContext())
        {
            second.Shipments.Add(Shipment.Pack("Riyadh", Start));
            second.SaveChanges();
        }

        Assert.False(ran);
    }

    [Fact]
    public void AfterCommit_RefusesAContextWithoutMajalInterceptors()
    {
        using var plain = new DbContext(new DbContextOptionsBuilder().UseSqlite(_connection).Options);

        Assert.Throws<InvalidOperationException>(() => plain.AfterCommit(() => { }));
    }

    // Global-or-mine reads

    [Fact]
    public void VisibleOrGlobal_ShowsTheScopesRowsAndTheGlobalOnes()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<ScopedDbContext>().UseSqlite(connection).Options;
        using (var setup = new ScopedDbContext(options, DataScope<Guid>.Unrestricted))
        {
            setup.Database.EnsureCreated();
            setup.Announcements.AddRange(
                Announcement.In(null, "Everyone"),
                Announcement.In(North, "North only"),
                Announcement.In(South, "South only"));
            setup.SaveChanges();
        }

        using var north = new ScopedDbContext(options, DataScope<Guid>.To(North));
        using var everyone = new ScopedDbContext(options, DataScope<Guid>.Unrestricted);

        Assert.Equal(["Everyone", "North only"],
            north.Announcements.VisibleOrGlobal(north.Scope).Select(a => a.Text).OrderBy(t => t).ToList());
        Assert.Equal(["North only"], north.Announcements.Select(a => a.Text).ToList());
        Assert.Equal(3, everyone.Announcements.VisibleOrGlobal(everyone.Scope).Count());

        var global = north.Announcements.VisibleOrGlobal(north.Scope).Single(a => a.BranchId == null);
        north.Announcements.Remove(global);
        Assert.Throws<ScopeViolationException>(() => north.SaveChanges());
    }

    [Fact]
    public void VisibleOrGlobal_RefusesAnEntityWithoutAMatchingScopeKey()
    {
        var options = new DbContextOptionsBuilder<ScopedDbContext>().UseSqlite(_connection).Options;
        using var north = new ScopedDbContext(options, DataScope<Guid>.To(North));

        Assert.Throws<InvalidOperationException>(() => north.Set<Ticket>().VisibleOrGlobal(DataScope<string>.To("x")));
    }

    // Errors

    [Fact]
    public void ScopeViolation_IsAForbiddenException()
    {
        var error = new ScopeViolationException("nope");

        Assert.IsAssignableFrom<ForbiddenException>(error);
        Assert.Equal("out_of_scope", error.Code);
        Assert.Equal("forbidden", new ForbiddenException("nope").Code);
    }
}
