// These tests corrupt rows on purpose.
#pragma warning disable MJ116

using System.Data.Common;
using EShop;
using EShop.Catalog;
using EShop.Sales;
using EShop.Sales.Orders;
using EShop.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Majal.FunctionalTests;

/// <summary>What EF Core writes for immutable aggregates.</summary>
public abstract class PersistenceTests(ShopApp shop)
{
    private static readonly OrderLine Line = new(ProductId.New(), Sku.Create("ABC"), "Goods", Quantity.Create(1), Money.Create(10m));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Tables_belong_to_their_module() => await InScopeAsync(work =>
    {
        var table = work.Db.Model.FindEntityType(typeof(OrderRow))!;
        Assert.Equal(work.Db.Database.IsNpgsql() ? "sales.orders" : "sales_orders", table.GetSchemaQualifiedTableName());
        return Task.CompletedTask;
    });

    [Fact]
    public async Task An_aggregate_comes_back_as_it_was_saved()
    {
        var placed = await PlaceAsync();

        await InScopeAsync(async work =>
        {
            var found = Assert.IsType<Order.Open>(await work.Orders.FindAsync(placed.Id, Ct));
            Assert.Equal(placed.Lines, found.Lines);
            Assert.Equal(placed.Address, found.Address);
            Assert.Equal(1, found.Version);
        });
    }

    [Fact]
    public async Task Only_changed_columns_are_updated()
    {
        var placed = await PlaceAsync();

        await InScopeAsync(async work =>
        {
            var open = (Order.Open)(await work.Orders.FindAsync(placed.Id, Ct))!;
            _ = work.Orders.Save(open.Pay(PaymentId.New(), Money.Create(10m), DateTimeOffset.UtcNow));

            var row = Assert.Single(work.Db.ChangeTracker.Entries());
            Assert.Equal(EntityState.Modified, row.State);
            Assert.Equal(["State", "Version"], row.Properties.Where(p => p.IsModified).Select(p => p.Metadata.Name).Order());
            Assert.False(row.ComplexCollection(nameof(OrderRow.Lines)).IsModified);
            Assert.DoesNotContain(row.ComplexProperty(nameof(OrderRow.Address)).Properties, p => p.IsModified);
        });
    }

    [Fact]
    public async Task Several_saves_in_one_unit_of_work_are_one_version()
    {
        var placed = await PlaceAsync();

        await InScopeAsync(async work =>
        {
            var open = (Order.Open)(await work.Orders.FindAsync(placed.Id, Ct))!;
            var more = work.Orders.Save(open.AddLine(Line)).StateOrThrow();
            _ = work.Orders.Save(more.Pay(PaymentId.New(), Money.Create(20m), DateTimeOffset.UtcNow));
            Assert.Null(await work.Unit.CommitAsync(Ct));
        });

        await InScopeAsync(async work =>
        {
            var paid = Assert.IsType<Order.Paid>(await work.Orders.FindAsync(placed.Id, Ct));
            Assert.Equal((2, 2), (paid.Lines.Count, paid.Version));
        });
    }

    [Fact]
    public async Task Every_commit_moves_the_version_on()
    {
        await InScopeAsync(async work =>
        {
            var order = work.Orders.Save(Order.Place(CustomerId.New(), new Address("1 Main St", "Khartoum"), NonEmptyList.Of(Line))).StateOrThrow();
            for (var version = 1; version <= 3; version++)
            {
                Assert.Null(await work.Unit.CommitAsync(Ct));
                Assert.Equal((version, version), (order.Version, await work.Rows.Where(o => o.Id == order.Id).Select(o => o.Version).SingleAsync(Ct)));
                order = work.Orders.Save(order.AddLine(Line)).StateOrThrow();
            }
        });

        var placed = await PlaceAsync();
        await InScopeAsync(async work =>
        {
            var open = (Order.Open)(await work.Orders.FindAsync(placed.Id, Ct))!;
            open = work.Orders.Save(open.AddLine(Line)).StateOrThrow();
            Assert.Null(await work.Unit.CommitAsync(Ct));
            open = work.Orders.Save(open.AddLine(Line)).StateOrThrow();
            Assert.Null(await work.Unit.CommitAsync(Ct));
            Assert.Equal((3, 3), (open.Version, await work.Rows.Where(o => o.Id == open.Id).Select(o => o.Version).SingleAsync(Ct)));
        });
    }

    [Fact]
    public async Task Two_successors_of_one_snapshot_cannot_both_be_saved()
    {
        var placed = await PlaceAsync();

        await InScopeAsync(async work =>
        {
            var open = (Order.Open)(await work.Orders.FindAsync(placed.Id, Ct))!;
            _ = work.Orders.Save(open.AddLine(Line));
            Assert.Throws<StaleSnapshotException>(() => work.Orders.Save(open.Cancel(null)));
        });
    }

    [Fact]
    public async Task A_change_made_in_between_is_a_conflict()
    {
        var placed = await PlaceAsync();

        await InScopeAsync(async first =>
        {
            var open = (Order.Open)(await first.Orders.FindAsync(placed.Id, Ct))!;
            await InScopeAsync(async second =>
            {
                _ = second.Orders.Save(((Order.Open)(await second.Orders.FindAsync(placed.Id, Ct))!).Cancel("first"));
                Assert.Null(await second.Unit.CommitAsync(Ct));
            });

            _ = first.Orders.Save(open.AddLine(Line));
            Assert.Equal("concurrency", (await first.Unit.CommitAsync(Ct))?.Code);
        });
    }

    [Fact]
    public async Task Rows_are_queried_by_state_and_by_value()
    {
        var placed = await PlaceAsync();

        await InScopeAsync(async work =>
        {
            Assert.True(await work.Rows.InState<Order.Open>().AnyAsync(o => o.Id == placed.Id, Ct));
            Assert.False(await work.Rows.InState<Order.Paid>().AnyAsync(o => o.Id == placed.Id, Ct));
            Assert.True(await work.Rows.AnyAsync(o => o.Id == placed.Id && o.Address.City == "Khartoum", Ct));
        });
    }

    [Fact]
    public async Task The_value_inside_a_value_object_is_queried()
    {
        var placed = await PlaceAsync();

        await InScopeAsync(async work =>
        {
            var own = work.Rows.Where(o => o.Id == placed.Id);
            Assert.Equal(10m, await own.Select(o => o.Lines!.Sum(l => l.Price.Value)).SingleAsync(Ct));
            Assert.True(await own.AnyAsync(o => o.Lines!.Any(l => l.Sku.Value.StartsWith("AB")), Ct));
            Assert.True(await own.AnyAsync(o => o.Lines!.Any(l => l.Quantity.Value > 0), Ct));
            Assert.Equal(placed.Id.Value, await own.Where(o => o.Id.Value == placed.Id.Value).Select(o => o.Id.Value).SingleAsync(Ct));

            _ = work.Orders.Save(((Order.Open)(await work.Orders.FindAsync(placed.Id, Ct))!).Pay(PaymentId.New(), Money.Create(10m), DateTimeOffset.UtcNow));
            Assert.Null(await work.Unit.CommitAsync(Ct));
            Assert.Equal(10m, await own.SumAsync(o => o.Payment!.Amount.Value, Ct));
            Assert.Equal(1, await own.CountAsync(o => o.Payment!.Amount.Value > 9.5m, Ct));
        });
    }

    [Theory]
    [InlineData("paid")]
    [InlineData("nonsense")]
    public async Task The_database_refuses_an_invalid_state(string state)
    {
        var placed = await PlaceAsync();

        await InScopeAsync(work => Assert.ThrowsAnyAsync<DbException>(() =>
            work.Db.Set<OrderRow>().Where(o => o.Id == placed.Id).ExecuteUpdateAsync(o => o.SetProperty(x => x.State, state), Ct)));
    }

    [Fact]
    public async Task A_row_that_is_no_valid_state_does_not_load()
    {
        var placed = await PlaceAsync();

        await InScopeAsync(async work =>
        {
            // An empty list passes the check constraint, which only asks for a value.
            await work.Db.Set<OrderRow>().Where(o => o.Id == placed.Id).ExecuteUpdateAsync(o => o.SetProperty(x => x.Lines, new List<OrderLine>()), Ct);
            await Assert.ThrowsAsync<CorruptRowException>(() => work.Orders.FindAsync(placed.Id, Ct));
        });
    }

    private async Task<Order.Open> PlaceAsync()
    {
        Order.Open? placed = null;
        await InScopeAsync(async work =>
        {
            placed = work.Orders.Save(Order.Place(CustomerId.New(), new Address("1 Main St", "Khartoum"), NonEmptyList.Of(Line))).StateOrThrow();
            Assert.Null(await work.Unit.CommitAsync(Ct));
        });
        return placed!;
    }

    private async Task InScopeAsync(Func<Work, Task> run)
    {
        await using var scope = shop.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.ActAsSystem();
        await run(new Work(services.GetRequiredService<ShopDb>(), services.GetRequiredService<IRepository<Order, OrderId>>(),
            services.GetRequiredService<IQueryable<OrderRow>>(), services.GetRequiredService<IUnitOfWork>()));
    }

    private sealed record Work(ShopDb Db, IRepository<Order, OrderId> Orders, IQueryable<OrderRow> Rows, IUnitOfWork Unit);
}
