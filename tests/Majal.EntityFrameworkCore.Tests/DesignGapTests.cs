using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

[assembly: Majal.TranslatableOptions("en", "ar")]

namespace Majal.EntityFrameworkCore.Tests;

[Entity, Aggregate, SoftDeletable, Auditable]
public sealed partial class Folder
{
    private readonly List<Doc> _docs = [];
    private readonly List<Draft> _drafts = [];

    public string Slug { get; private set; } = string.Empty;
    public IReadOnlyList<Doc> Docs => _docs;
    public IReadOnlyList<Draft> Drafts => _drafts;

    public static Folder Named(string slug) => new() { Slug = slug };

    public void AddDoc(string title)
    {
        _docs.Add(Doc.Titled(title));
        Touch();
    }

    public void AddDraft(string title)
    {
        _drafts.Add(Draft.Titled(title));
        Touch();
    }

    public void RemoveDoc(Doc doc)
    {
        _docs.Remove(doc);
        Touch();
    }
}

[Entity]
public sealed partial class Doc
{
    public string Title { get; private set; } = string.Empty;
    public static Doc Titled(string title) => new() { Title = title };
}

[Entity, SoftDeletable]
public sealed partial class Draft
{
    public string Title { get; private set; } = string.Empty;
    public static Draft Titled(string title) => new() { Title = title };
}

[Entity]
public sealed partial class Sign
{
    public LocalizedText Title { get; private set; } = null!;
    public Localized<Guid?> Logo { get; private set; } = Localized<Guid?>.Empty;

    public static Sign Of(LocalizedText title, Localized<Guid?> logo) => new() { Title = title, Logo = logo };
}

[ValueObject<string>]
public readonly partial struct CustomerName
{
    public const int MaxLength = 80;
}

public enum ShippingState { Pending, Packed, Shipped }

public readonly record struct StructPing(Guid ItemId) : IDomainEvent;

public sealed class StructPingReaction(StructEventContext db) : IDomainEventReaction<StructPing>
{
    public Task ReactAsync(StructPing ev, CancellationToken cancellationToken)
    {
        db.Stock.Add(StockItem.Of($"Ping-{ev.ItemId}", 1));
        return Task.CompletedTask;
    }
}

[Entity]
public sealed partial class ShippingOrder
{
    public ShippingState State { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public static ShippingOrder Create(ShippingState state, string code) => new() { State = state, Code = code };
}

[Entity, Aggregate<StructPing>]
public sealed partial class ParcelPing
{
    public string Code { get; private set; } = string.Empty;
    public static ParcelPing Create(string code)
    {
        var p = new ParcelPing { Code = code };
        p.Raise(new StructPing(p.Id));
        return p;
    }
}

[Entity]
public sealed partial class CustomerSearchRow
{
    [Searchable] public CustomerName Name { get; private set; }
    public static CustomerSearchRow Named(string name) => new() { Name = CustomerName.Create(name) };
}

[Entity]
public partial class BaseShape
{
    public string Label { get; protected set; } = string.Empty;
}

public partial class DerivedSoftShape : BaseShape, ISoftDeletable
{
    public DateTimeOffset? DeletedAt { get; private set; }
    public bool IsDeleted => DeletedAt is not null;
    public void Delete(DateTimeOffset now) => DeletedAt ??= now;
    public void Restore() => DeletedAt = null;
    public static DerivedSoftShape Create(string label) => new() { Label = label };
}

public sealed class FolderContext(DbContextOptions<FolderContext> options) : MajalDbContext(options)
{
    public DbSet<Folder> Folders => Set<Folder>();
    public DbSet<Sign> Signs => Set<Sign>();
    public DbSet<CustomerSearchRow> Customers => Set<CustomerSearchRow>();
    public DbSet<BaseShape> Shapes => Set<BaseShape>();
    public DbSet<ShippingOrder> Shipments => Set<ShippingOrder>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.RegisterValueObjectsConventions();
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<Folder>().HasIndex(f => f.Slug).IsUnique();
        builder.Entity<Folder>().HasMany(f => f.Docs).WithOne().IsRequired().OnDelete(DeleteBehavior.Cascade);
        builder.Entity<Folder>().HasMany(f => f.Drafts).WithOne().IsRequired().OnDelete(DeleteBehavior.Cascade);
        builder.Entity<DerivedSoftShape>();
    }
}

public sealed class FlakyReaction : IDomainEventReaction<OrderPlaced>
{
    public static int Calls;

    public Task ReactAsync(OrderPlaced placed, CancellationToken cancellationToken) =>
        ++Calls == 1 ? throw new TimeoutException("transient") : Task.CompletedTask;
}

public sealed class CountingReaction : IDomainEventReaction<OrderPlaced>
{
    public static int Calls;

    public Task ReactAsync(OrderPlaced placed, CancellationToken cancellationToken)
    {
        Calls++;
        return Task.CompletedTask;
    }
}

public sealed class SavingReaction(InventoryContext db) : IDomainEventReaction<OrderPlaced>
{
    public async Task ReactAsync(OrderPlaced placed, CancellationToken cancellationToken)
    {
        db.Stock.Add(StockItem.Of("Saved by the reaction", 1));
        await db.SaveChangesAsync(cancellationToken);
    }
}

public sealed class ThrowingInvalidator : ICacheInvalidator
{
    public Task InvalidateAsync(IReadOnlyCollection<string> tags, CancellationToken cancellationToken) =>
        throw new IOException("cache down");
}

/// <summary>Regression tests for the design gaps found by probing edge cases.</summary>
public sealed class DesignGapTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public DesignGapTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    private FolderContext Folders()
    {
        var db = new FolderContext(new DbContextOptionsBuilder<FolderContext>().UseSqlite(_connection).Options);
        db.Database.EnsureCreated();
        return db;
    }

    private ServiceProvider Services(Action<IServiceCollection> register)
    {
        var services = new ServiceCollection().AddDbContext<InventoryContext>(o => o.UseSqlite(_connection));
        register(services);
        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<InventoryContext>().Database.EnsureCreated();
        return provider;
    }

    [Fact]
    public void AFailedReaction_RunsAgainOnTheNextSave_AndTheOthersDoNot()
    {
        FlakyReaction.Calls = 0;
        CountingReaction.Calls = 0;
        using var provider = Services(s => s
            .AddMajalDomainEventReaction<OrderPlaced, CountingReaction>()
            .AddMajalDomainEventReaction<OrderPlaced, FlakyReaction>());
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryContext>();

        db.Orders.Add(Order.Place("Tea", 1));
        Assert.Throws<TimeoutException>(() => db.SaveChanges());
        db.SaveChanges();

        Assert.Equal(2, FlakyReaction.Calls);
        Assert.Equal(1, CountingReaction.Calls);
    }

    [Fact]
    public async Task AReactionThatSaves_IsRefused_AndNothingIsWritten()
    {
        using var provider = Services(s => s.AddMajalDomainEventReaction<OrderPlaced, SavingReaction>());
        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryContext>();
            db.Orders.Add(Order.Place("Tea", 1));
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(TestContext.Current.CancellationToken));
            Assert.Contains("inside a domain event reaction", error.Message);
        }

        await using var check = provider.CreateAsyncScope();
        var read = check.ServiceProvider.GetRequiredService<InventoryContext>();
        Assert.Equal(0, read.Orders.Count());
        Assert.Equal(0, read.Stock.Count());
    }

    [Fact]
    public void ANewedUpContext_RunsReactions_FromItsServices()
    {
        CountingReaction.Calls = 0;
        using var provider = new ServiceCollection()
            .AddMajalDomainEventReaction<OrderPlaced, CountingReaction>()
            .BuildServiceProvider();
        using var db = new InventoryContext(new DbContextOptionsBuilder<InventoryContext>().UseSqlite(_connection).Options)
        {
            Services = provider,
        };
        db.Database.EnsureCreated();

        db.Orders.Add(Order.Place("Tea", 1));
        db.SaveChanges();

        Assert.Equal(1, CountingReaction.Calls);
    }

    [Fact]
    public void AFailingInvalidator_DoesNotFailACommittedSave()
    {
        using var provider = Services(s => s.AddSingleton<ICacheInvalidator, ThrowingInvalidator>());
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryContext>();
            db.Stock.Add(StockItem.Of("Tea", 5));
            db.SaveChanges();
        }

        using var check = provider.CreateScope();
        Assert.Equal(1, check.ServiceProvider.GetRequiredService<InventoryContext>().Stock.Count());
    }

    [Fact]
    public void ARestrictedScope_CannotWriteOutsideIt()
    {
        var north = Guid.CreateVersion7();
        var south = Guid.CreateVersion7();
        var options = new DbContextOptionsBuilder<ScopedDbContext>().UseSqlite(_connection).Options;
        Guid ticketId;
        using (var setup = new ScopedDbContext(options, DataScope<Guid>.Unrestricted))
        {
            setup.Database.EnsureCreated();
            var ticket = Ticket.In(south, "Theirs");
            setup.Tickets.Add(ticket);
            setup.SaveChanges();
            ticketId = ticket.Id;
        }

        using (var db = new ScopedDbContext(options, DataScope<Guid>.To(north)))
        {
            db.Tickets.Add(Ticket.In(south, "Planted"));
            var error = Assert.Throws<ScopeViolationException>(() => db.SaveChanges());
            Assert.Equal("out_of_scope", error.Code);
        }

        using (var db = new ScopedDbContext(options, DataScope<Guid>.To(north)))
        {
            var theirs = db.Tickets.IgnoreQueryFilters(MajalQueryFilters.ScopeOnly).Single(t => t.Id == ticketId);
            db.Tickets.Remove(theirs);
            Assert.Throws<ScopeViolationException>(() => db.SaveChanges());
        }

        using (var db = new ScopedDbContext(options, DataScope<Guid>.To(north)))
        {
            db.Tickets.Add(Ticket.In(north, "Ours"));
            db.Wallets.Add(Wallet.For(south, "Owner keys are not scope-filtered"));
            db.SaveChanges();
        }

        using var all = new ScopedDbContext(options, DataScope<Guid>.Unrestricted);
        Assert.Equal(["Ours", "Theirs"], all.Tickets.Select(t => t.Title).OrderBy(t => t).ToList());
    }

    [Fact]
    public void ThePool_WorksWhenItRegistersTheInterceptors()
    {
        using var provider = new ServiceCollection()
            .AddDbContextPool<FolderContext>(o => o.UseSqlite(_connection).AddMajalInterceptors())
            .BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FolderContext>();
        db.Database.EnsureCreated();

        var folder = Folder.Named("pooled");
        db.Folders.Add(folder);
        db.SaveChanges();
        folder.AddDoc("one");
        db.SaveChanges();

        Assert.Equal(1u, folder.Version);
    }

    [Fact]
    public void RegisteringTheInterceptorsTwice_AppliesTheRulesOnce()
    {
        var builder = new DbContextOptionsBuilder<FolderContext>().UseSqlite(_connection);
        builder.AddMajalInterceptors();
        builder.AddMajalInterceptors();
        using var db = new FolderContext(builder.Options);
        db.Database.EnsureCreated();

        var folder = Folder.Named("twice");
        db.Folders.Add(folder);
        db.SaveChanges();
        folder.AddDoc("one");
        db.SaveChanges();

        Assert.Equal(1u, folder.Version);
    }

    [Fact]
    public void SoftDeletingAParent_KeepsItsChildren_AndSoftDeletesTheSoftDeletableOnes()
    {
        Guid removedDoc;
        using (var db = Folders())
        {
            var folder = Folder.Named("parent");
            folder.AddDoc("kept");
            folder.AddDoc("removed");
            folder.AddDraft("draft");
            db.Folders.Add(folder);
            db.SaveChanges();

            var doc = folder.Docs.Single(d => d.Title == "removed");
            removedDoc = doc.Id;
            folder.RemoveDoc(doc);
            db.Folders.Remove(folder);
            db.SaveChanges();
        }

        using var read = Folders();
        Assert.Empty(read.Folders.ToList());
        Assert.NotNull(read.Folders.IgnoreQueryFilters(MajalQueryFilters.SoftDeleteOnly).Single().DeletedAt);
        Assert.Equal(["kept"], read.Set<Doc>().Select(d => d.Title).ToList());
        Assert.DoesNotContain(read.Set<Doc>(), d => d.Id == removedDoc);
        Assert.NotNull(read.Set<Draft>().IgnoreQueryFilters(MajalQueryFilters.SoftDeleteOnly).Single().DeletedAt);
    }

    [Fact]
    public async Task EnsureUnique_SeesSoftDeletedRows_LikeTheUniqueIndex()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = Folders();
        var old = Folder.Named("taken");
        db.Folders.Add(old);
        db.SaveChanges();
        db.Folders.Remove(old);
        db.SaveChanges();

        var error = await Assert.ThrowsAsync<DomainException>(() =>
            db.Folders.EnsureUniqueAsync(f => f.Slug == "taken", null, "The slug is taken.", cancellationToken: ct));
        Assert.Equal("not_unique", error.Code);

        await db.Folders.EnsureUniqueAsync(f => f.Slug == "taken", null, "The slug is taken.",
            ignoreQueryFilters: false, cancellationToken: ct);
    }

    [Fact]
    public void LocalizedValues_RoundTripAsJson_AndABadStoredValueStillReads()
    {
        var logo = Guid.CreateVersion7();
        using (var db = Folders())
        {
            db.Signs.Add(Sign.Of(new LocalizedText("Hi", "مرحبا"), new Localized<Guid?>(logo, null)));
            db.SaveChanges();
        }

        using (var read = Folders())
        {
            var sign = read.Signs.Single();
            Assert.Equal("مرحبا", sign.Title.Ar);
            Assert.Equal(logo, sign.Logo.In("ar"));
        }

        using (var raw = Folders())
            raw.Database.ExecuteSqlRaw("UPDATE Signs SET Title = {0}", "{\"En\":\"Hi\",\"Ar\":\"\"}");

        using var again = Folders();
        Assert.Equal("", again.Signs.Single().Title.Ar);
    }

    [Fact]
    public void UncommittedTransactionDispose_DropsAfterCommitAndCacheInvalidation()
    {
        var invalidator = new RecordingInvalidator();
        var afterCommitRuns = 0;
        using var provider = Services(s => s.AddSingleton<ICacheInvalidator>(invalidator));
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryContext>();

        using (var tx = db.Database.BeginTransaction())
        {
            db.Stock.Add(StockItem.Of("RolledBack", 1));
            db.AfterCommit(() => afterCommitRuns++);
            db.SaveChanges();
            // Dispose without Commit() or Rollback()
        }

        db.Stock.Add(StockItem.Of("Committed", 2));
        db.SaveChanges();

        Assert.Equal(0, afterCommitRuns);
        Assert.Single(invalidator.Invalidated);
    }

    [Fact]
    public void PooledNoTrackingContext_DoesNotLeakReadOnlyOrServicesAcrossLeases()
    {
        using var provider = new ServiceCollection()
            .AddDbContextPool<FolderContext>(o => o
                .UseSqlite(_connection)
                .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
                .AddMajalInterceptors())
            .BuildServiceProvider();

        using (var s1 = provider.CreateScope())
        {
            var db1 = s1.ServiceProvider.GetRequiredService<FolderContext>();
            db1.Database.EnsureCreated();
            db1.Services = s1.ServiceProvider;
            db1.IsReadOnly = true;
            Assert.True(db1.IsReadOnly);
        }

        using (var s2 = provider.CreateScope())
        {
            var db2 = s2.ServiceProvider.GetRequiredService<FolderContext>();
            Assert.False(db2.IsReadOnly);
            Assert.Null(db2.Services);
            db2.Folders.Add(Folder.Named("after-pool"));
            db2.SaveChanges();
        }
    }

    [Fact]
    public void SearchableStringValueObject_AndDerivedSoftDeletableTph_Work()
    {
        using var db = Folders();
        db.Customers.Add(CustomerSearchRow.Named("Ada Lovelace"));
        db.Customers.Add(CustomerSearchRow.Named("Grace Hopper"));
        db.Shapes.Add(DerivedSoftShape.Create("active"));
        var deleted = DerivedSoftShape.Create("deleted");
        db.Shapes.Add(deleted);
        db.SaveChanges();

        db.Shapes.Remove(deleted);
        db.SaveChanges();

        Assert.Equal(["Ada Lovelace"], db.Customers.Search("love").Select(c => (string)c.Name).ToList());
        Assert.Single(db.Shapes.ToList());
        Assert.Equal(2, db.Shapes.IgnoreQueryFilters(MajalQueryFilters.SoftDeleteOnly).Count());
    }

    [Fact]
    public void RecordStructDomainEvents_RunReactionsInsideSave()
    {
        using var provider = new ServiceCollection()
            .AddDbContext<StructEventContext>(o => o.UseSqlite(_connection))
            .AddMajal(m => m.AddMajalEntityFrameworkCoreTests())
            .AddMajalDomainEventReaction<StructPing, StructPingReaction>()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StructEventContext>();
        db.Database.EnsureCreated();
        db.Parcels.Add(ParcelPing.Create("P1"));
        db.SaveChanges();

        Assert.Equal(1, db.Set<StockItem>().Count());
    }

    [Fact]
    public async Task StringStoredEnum_KeysetPagination_PagesCleanly()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = Folders();
        db.Shipments.AddRange(
            ShippingOrder.Create(ShippingState.Shipped, "S1"),
            ShippingOrder.Create(ShippingState.Pending, "P1"),
            ShippingOrder.Create(ShippingState.Packed, "K1"));
        db.SaveChanges();

        var page1 = await db.Shipments.ToKeysetPageAsync(
            KeysetRequest.First(2),
            o => o.Ascending(x => x.State),
            ct);
        var page2 = await db.Shipments.ToKeysetPageAsync(
            new KeysetRequest(After: page1.EndCursor, Size: 2),
            o => o.Ascending(x => x.State),
            ct);

        Assert.Equal([ShippingState.Packed, ShippingState.Pending], page1.Items.Select(i => i.State).ToList());
        Assert.Equal([ShippingState.Shipped], page2.Items.Select(i => i.State).ToList());
    }

    private sealed class RecordingInvalidator : ICacheInvalidator
    {
        public List<string> Invalidated { get; } = [];
        public Task InvalidateAsync(IReadOnlyCollection<string> tags, CancellationToken cancellationToken)
        {
            Invalidated.AddRange(tags);
            return Task.CompletedTask;
        }
    }
}

public sealed class StructEventContext(DbContextOptions<StructEventContext> options) : MajalDbContext(options)
{
    public DbSet<ParcelPing> Parcels => Set<ParcelPing>();
    public DbSet<StockItem> Stock => Set<StockItem>();
}
