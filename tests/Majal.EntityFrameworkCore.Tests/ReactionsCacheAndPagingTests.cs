using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Majal.EntityFrameworkCore.Tests;

public sealed record OrderPlaced(Guid OrderId, string Product, int Quantity) : IDomainEvent;

public sealed record StockRanLow(string Product) : IDomainEvent;

[Entity, Aggregate]
public sealed partial class Order
{
    public string Product { get; private set; } = string.Empty;
    public int Quantity { get; private set; }

    public static Order Place(string product, int quantity)
    {
        var order = new Order { Product = product, Quantity = quantity };
        order.Raise(new OrderPlaced(order.Id, product, quantity));
        return order;
    }
}

[ValueObject<string>]
public readonly partial struct Sku;

[ValueObject<int>]
public readonly partial struct Shelf;

[Entity, Aggregate, Cached("catalog")]
public sealed partial class StockItem
{
    public string Product { get; private set; } = string.Empty;
    public int Quantity { get; private set; }
    public Sku Sku { get; private set; }
    public Shelf Shelf { get; private set; }

    public static StockItem Of(string product, int quantity, int shelf = 1) =>
        new() { Product = product, Quantity = quantity, Sku = Sku.Create(product.ToUpperInvariant()), Shelf = Shelf.Create(shelf) };

    public void Take(int quantity)
    {
        Guard.Against(quantity > Quantity, $"Only {Quantity} {Product} left.", "out_of_stock");
        Quantity -= quantity;
        if (Quantity < 2) Raise(new StockRanLow(Product));
    }
}

[Entity]
public sealed partial class RestockRequest
{
    public string Product { get; private set; } = string.Empty;

    public static RestockRequest For(string product) => new() { Product = product };
}

public sealed class InventoryContext(DbContextOptions<InventoryContext> options) : MajalDbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<StockItem> Stock => Set<StockItem>();
    public DbSet<RestockRequest> Restocks => Set<RestockRequest>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.RegisterValueObjectsConventions();
    }
}

public sealed class ReserveStock(InventoryContext db) : IDomainEventReaction<OrderPlaced>
{
    public async Task ReactAsync(OrderPlaced placed, CancellationToken cancellationToken)
    {
        var item = await db.Stock.SingleAsync(s => s.Product == placed.Product, cancellationToken);
        item.Take(placed.Quantity);
    }
}

public sealed class RequestRestock(InventoryContext db) : IDomainEventReaction<StockRanLow>
{
    public Task ReactAsync(StockRanLow low, CancellationToken cancellationToken)
    {
        db.Restocks.Add(RestockRequest.For(low.Product));
        return Task.CompletedTask;
    }
}

public sealed class RecordingInvalidator : ICacheInvalidator
{
    public List<string[]> Calls { get; } = [];

    public Task InvalidateAsync(IReadOnlyCollection<string> tags, CancellationToken cancellationToken)
    {
        Calls.Add([.. tags.Order()]);
        return Task.CompletedTask;
    }
}

public sealed class ReactionsCacheAndPagingTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly ServiceProvider _services;
    private readonly RecordingInvalidator _invalidator = new();

    public ReactionsCacheAndPagingTests()
    {
        _connection.Open();
        _services = new ServiceCollection()
            .AddDbContext<InventoryContext>(options => options.UseSqlite(_connection))
            .AddMajalDomainEventReaction<OrderPlaced, ReserveStock>()
            .AddMajalDomainEventReaction<StockRanLow, RequestRestock>()
            .AddSingleton<ICacheInvalidator>(_invalidator)
            .BuildServiceProvider();

        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryContext>();
        db.Database.EnsureCreated();
        db.Stock.AddRange(StockItem.Of("Tea", 5), StockItem.Of("Coffee", 1));
        db.SaveChanges();
        _invalidator.Calls.Clear();
    }

    public void Dispose()
    {
        _services.Dispose();
        _connection.Dispose();
    }

    private T InScope<T>(Func<InventoryContext, T> work)
    {
        using var scope = _services.CreateScope();
        return work(scope.ServiceProvider.GetRequiredService<InventoryContext>());
    }

    private Task<T> InScopeAsync<T>(Func<InventoryContext, Task<T>> work)
    {
        var scope = _services.CreateAsyncScope();
        return Run();

        async Task<T> Run()
        {
            await using (scope) return await work(scope.ServiceProvider.GetRequiredService<InventoryContext>());
        }
    }

    [Fact]
    public async Task Reactions_RunInTheSameSave_IncludingReactionsToTheirOwnEvents()
    {
        await InScopeAsync(async db =>
        {
            var order = Order.Place("Tea", 4);
            db.Orders.Add(order);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);

            Assert.Single(order.DomainEvents); // still there for publishing after the commit
            return 0;
        });

        var (tea, restocks) = InScope(db => (db.Stock.Single(s => s.Product == "Tea").Quantity,
            db.Restocks.Select(r => r.Product).ToList()));
        Assert.Equal(1, tea);
        Assert.Equal(["Tea"], restocks);
    }

    [Fact]
    public async Task AFailingReaction_AbortsTheWholeSave()
    {
        var error = await Assert.ThrowsAsync<DomainException>(() => InScopeAsync(async db =>
        {
            db.Orders.Add(Order.Place("Coffee", 3));
            return await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }));

        Assert.Equal("out_of_stock", error.Code);
        Assert.Equal(0, InScope(db => db.Orders.Count()));
    }

    [Fact]
    public void Reactions_RunOncePerEvent_AcrossSaves()
    {
        InScope(db =>
        {
            var order = Order.Place("Tea", 1);
            db.Orders.Add(order);
            db.SaveChanges();
            db.SaveChanges();
            return 0;
        });

        Assert.Equal(4, InScope(db => db.Stock.Single(s => s.Product == "Tea").Quantity));
    }

    [Fact]
    public void ChangingACachedEntity_InvalidatesItsTags_AfterTheSave()
    {
        InScope(db =>
        {
            db.Restocks.Add(RestockRequest.For("Milk"));
            db.SaveChanges();
            Assert.Empty(_invalidator.Calls);

            db.Stock.Single(s => s.Product == "Tea").Take(1);
            db.SaveChanges();
            return 0;
        });

        Assert.Equal([["catalog"]], _invalidator.Calls);
    }

    [Fact]
    public void InsideATransaction_InvalidatesOnCommit_AndNotOnRollback()
    {
        InScope(db =>
        {
            using (var rolledBack = db.Database.BeginTransaction())
            {
                db.Stock.Add(StockItem.Of("Cocoa", 3));
                db.SaveChanges();
                rolledBack.Rollback();
            }

            Assert.Empty(_invalidator.Calls);
            db.ChangeTracker.Clear();

            using var committed = db.Database.BeginTransaction();
            db.Stock.Add(StockItem.Of("Matcha", 3));
            db.SaveChanges();
            Assert.Empty(_invalidator.Calls);

            committed.Commit();
            return 0;
        });

        Assert.Equal([["catalog"]], _invalidator.Calls);
    }

    [Fact]
    public async Task KeysetPages_WalkEveryRowOnce_ForwardAndBackward()
    {
        var ct = TestContext.Current.CancellationToken;
        await InScopeAsync(async db =>
        {
            db.Stock.AddRange(Enumerable.Range(1, 5).Select(i => StockItem.Of($"Item {i}", i)));
            return await db.SaveChangesAsync(ct);
        });

        var expected = InScope(db => db.Stock.OrderByDescending(s => s.Id).Select(s => s.Id).ToList());
        Assert.Equal(7, expected.Count);

        var seen = new List<Guid>();
        var request = KeysetRequest.First(3);
        var pages = new List<KeysetPage<Guid>>();
        while (true)
        {
            var page = await InScopeAsync(db => db.Stock.ToKeysetPageAsync(request, null, s => s.Id, ct));
            pages.Add(page);
            seen.AddRange(page.Items);
            if (!page.HasNext) break;
            request = new KeysetRequest(After: page.EndCursor, Size: 3);
        }

        Assert.Equal(expected, seen);
        Assert.Equal([3, 3, 1], pages.Select(p => p.Items.Count));
        Assert.False(pages[0].HasPrevious);
        Assert.True(pages[2].HasPrevious);

        var back = await InScopeAsync(db => db.Stock.ToKeysetPageAsync(
            new KeysetRequest(Before: pages[2].StartCursor, Size: 3), null, s => s.Id, ct));
        Assert.Equal(pages[1].Items, back.Items);
        Assert.True(back.HasPrevious);
        Assert.True(back.HasNext);
    }

    private async Task<List<string>> WalkProducts(Action<KeysetOrder<StockItem>> order, int size = 2)
    {
        var ct = TestContext.Current.CancellationToken;
        var products = new List<string>();
        var request = KeysetRequest.First(size);
        while (true)
        {
            var page = await InScopeAsync(db => db.Stock.ToKeysetPageAsync(request, order, s => s.Product, ct));
            products.AddRange(page.Items);
            if (!page.HasNext) return products;
            request = new KeysetRequest(After: page.EndCursor, Size: size);
        }
    }

    [Fact]
    public async Task KeysetPages_FollowTheGivenOrder_WithTheIdAsTieBreaker()
    {
        var ct = TestContext.Current.CancellationToken;
        await InScopeAsync(async db =>
        {
            db.Stock.AddRange(StockItem.Of("Apple", 3), StockItem.Of("Banana", 3), StockItem.Of("Cherry", 9));
            return await db.SaveChangesAsync(ct);
        });

        var products = await WalkProducts(o => o.Ascending(s => s.Quantity).Ascending(s => s.Product));
        Assert.Equal(["Coffee", "Apple", "Banana", "Tea", "Cherry"], products);
    }

    [Fact]
    public async Task KeysetPages_CanOrderByValueObjects()
    {
        var ct = TestContext.Current.CancellationToken;
        await InScopeAsync(async db =>
        {
            db.Stock.AddRange(StockItem.Of("Apple", 1, shelf: 2), StockItem.Of("Banana", 1, shelf: 1), StockItem.Of("Cherry", 1, shelf: 2));
            return await db.SaveChangesAsync(ct);
        });

        Assert.Equal(["Tea", "Coffee", "Cherry", "Banana", "Apple"], await WalkProducts(o => o.Descending(s => s.Sku)));
        Assert.Equal(["Banana", "Coffee", "Tea", "Apple", "Cherry"],
            await WalkProducts(o => o.Ascending(s => s.Shelf).Ascending(s => s.Sku)));
    }

    [Fact]
    public async Task KeysetCursor_SurvivesDeletingTheRowItCameFrom()
    {
        var ct = TestContext.Current.CancellationToken;
        await InScopeAsync(async db =>
        {
            db.Stock.AddRange(StockItem.Of("Apple", 1), StockItem.Of("Banana", 1));
            return await db.SaveChangesAsync(ct);
        });
        void ByProduct(KeysetOrder<StockItem> o) => o.Ascending(s => s.Product);

        var first = await InScopeAsync(db => db.Stock.ToKeysetPageAsync(KeysetRequest.First(2), ByProduct, ct));
        Assert.Equal(["Apple", "Banana"], first.Items.Select(s => s.Product));
        await InScopeAsync(async db =>
        {
            db.Stock.Remove(db.Stock.Single(s => s.Product == "Banana"));
            return await db.SaveChangesAsync(ct);
        });

        var next = await InScopeAsync(db => db.Stock.ToKeysetPageAsync(new KeysetRequest(After: first.EndCursor, Size: 2), ByProduct, ct));
        Assert.Equal(["Coffee", "Tea"], next.Items.Select(s => s.Product));
    }

    [Fact]
    public async Task KeysetPages_RefuseANullableKey_ButTakeAFallback()
    {
        var ct = TestContext.Current.CancellationToken;
        var error = await Assert.ThrowsAsync<ArgumentException>(() => InScopeAsync(db =>
            db.Stock.ToKeysetPageAsync(KeysetRequest.First(), o => o.Ascending(s => (int?)s.Quantity), ct)));
        Assert.Contains("can be null", error.Message);

        Assert.Equal(["Coffee", "Tea"], await WalkProducts(o => o.Ascending(s => (int?)s.Quantity ?? 0), size: 1));
    }

    [Fact]
    public async Task KeysetPages_RefuseAForeignCursor_AndTwoCursors()
    {
        var ct = TestContext.Current.CancellationToken;
        var error = await Assert.ThrowsAsync<DomainException>(() => InScopeAsync(db =>
            db.Stock.ToKeysetPageAsync(new KeysetRequest(After: "not-a-cursor"), cancellationToken: ct)));
        Assert.Equal("invalid_cursor", error.Code);

        var first = await InScopeAsync(db => db.Stock.ToKeysetPageAsync(KeysetRequest.First(1), cancellationToken: ct));
        var wrongOrder = await Assert.ThrowsAsync<DomainException>(() => InScopeAsync(db =>
            db.Stock.ToKeysetPageAsync(new KeysetRequest(After: first.EndCursor), o => o.Ascending(s => s.Product), ct)));
        Assert.Equal("invalid_cursor", wrongOrder.Code);

        await Assert.ThrowsAsync<ArgumentException>(() => InScopeAsync(db =>
            db.Stock.ToKeysetPageAsync(new KeysetRequest(first.EndCursor, first.EndCursor), cancellationToken: ct)));
    }

    [Fact]
    public async Task KeysetPages_ExplainAKeyThatCannotBeCompared()
    {
        var ct = TestContext.Current.CancellationToken;
        var first = await InScopeAsync(db => db.Stock.ToKeysetPageAsync(KeysetRequest.First(1), o => o.Ascending(s => s.Quantity > 2), ct));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => InScopeAsync(db => db.Stock.ToKeysetPageAsync(
            new KeysetRequest(After: first.EndCursor), o => o.Ascending(s => s.Quantity > 2), ct)));
        Assert.Contains("needs the < and > operators", error.Message);
    }

    [Fact]
    public async Task KeysetPages_CanStartAtTheLastPage_AndCountEveryRow()
    {
        var ct = TestContext.Current.CancellationToken;
        await InScopeAsync(async db =>
        {
            db.Stock.AddRange(Enumerable.Range(1, 5).Select(i => StockItem.Of($"Item {i}", i)));
            return await db.SaveChangesAsync(ct);
        });

        var expected = InScope(db => db.Stock.OrderByDescending(s => s.Id).Select(s => s.Id).ToList());

        var last = await InScopeAsync(db => db.Stock.ToKeysetPageAsync(
            KeysetRequest.LastPage(3) with { IncludeTotal = true }, null, s => s.Id, ct));
        Assert.Equal(expected[^3..], last.Items);
        Assert.True(last.HasPrevious);
        Assert.False(last.HasNext);
        Assert.Equal(7, last.TotalCount);

        var all = await InScopeAsync(db => db.Stock.ToKeysetPageAsync(KeysetRequest.LastPage(10), cancellationToken: ct));
        Assert.Equal(expected, all.Items.Select(s => s.Id));
        Assert.False(all.HasPrevious);
        Assert.Null(all.TotalCount);

        var previous = await InScopeAsync(db => db.Stock.ToKeysetPageAsync(
            new KeysetRequest(Before: last.StartCursor, Size: 3, IncludeTotal: true), null, s => s.Id, ct));
        Assert.Equal(expected[1..4], previous.Items);
        Assert.Equal(7, previous.TotalCount);

        var filtered = await InScopeAsync(db => db.Stock.Where(s => s.Quantity > 3).ToKeysetPageAsync(
            KeysetRequest.First(1) with { IncludeTotal = true }, cancellationToken: ct));
        Assert.Equal(InScope(db => db.Stock.Count(s => s.Quantity > 3)), filtered.TotalCount);
    }

    [Fact]
    public async Task KeysetCursor_StillWorks_WhenAFilterLeavesItsRowOut()
    {
        var ct = TestContext.Current.CancellationToken;
        await InScopeAsync(async db =>
        {
            db.Stock.AddRange(StockItem.Of("Apple", 3), StockItem.Of("Banana", 3), StockItem.Of("Cherry", 9));
            return await db.SaveChangesAsync(ct);
        });

        void Order(KeysetOrder<StockItem> o) => o.Ascending(s => s.Product);
        var first = await InScopeAsync(db => db.Stock.ToKeysetPageAsync(KeysetRequest.First(1), Order, s => s.Product, ct));
        Assert.Equal(["Apple"], first.Items);

        var page = await InScopeAsync(db => db.Stock.Where(s => s.Product != "Apple")
            .ToKeysetPageAsync(new KeysetRequest(After: first.EndCursor, Size: 10), Order, s => s.Product, ct));
        Assert.Equal(["Banana", "Cherry", "Coffee", "Tea"], page.Items);
        Assert.False(page.HasNext);
    }
}
