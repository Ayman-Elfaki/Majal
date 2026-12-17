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

public sealed class FolderContext(DbContextOptions<FolderContext> options) : MajalDbContext(options)
{
    public DbSet<Folder> Folders => Set<Folder>();
    public DbSet<Sign> Signs => Set<Sign>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<Folder>().HasIndex(f => f.Slug).IsUnique();
        builder.Entity<Folder>().HasMany(f => f.Docs).WithOne().IsRequired().OnDelete(DeleteBehavior.Cascade);
        builder.Entity<Folder>().HasMany(f => f.Drafts).WithOne().IsRequired().OnDelete(DeleteBehavior.Cascade);
        builder.Entity<Sign>().ComplexProperty(s => s.Title, c => c.ToJson());
        builder.Entity<Sign>().ComplexProperty(s => s.Logo, c => c.ToJson());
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
            .AddScoped<IDomainEventReaction<OrderPlaced>, CountingReaction>()
            .AddScoped<IDomainEventReaction<OrderPlaced>, FlakyReaction>());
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
        using var provider = Services(s => s.AddScoped<IDomainEventReaction<OrderPlaced>, SavingReaction>());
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
            .AddScoped<IDomainEventReaction<OrderPlaced>, CountingReaction>()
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
}
