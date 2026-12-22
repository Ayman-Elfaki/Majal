using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Majal.FunctionalTests.Fit;

public abstract class FitTests(VenueApp venue)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static OrderItem Item(string name, decimal price = 10, int quantity = 1) => new(ItemId.New(), name, Money.Create(price), quantity);

    private static T Accept<T>(Decision<T> decision)
        where T : class
    {
        Assert.True(decision.IsAccepted(out var value, out var refusal), refusal?.Message);
        return value;
    }

    private Task<T> SaveAsync<T>(Func<IServiceProvider, Task<T>> work) => venue.AsSystem(async services =>
    {
        var result = await work(services);
        Assert.Null(await services.GetRequiredService<IUnitOfWork>().CommitAsync(Ct));
        return result;
    });

    private Task<Order.Open> PlaceAsync(BranchId branch, params OrderItem[] items) =>
        SaveAsync(s => Task.FromResult(Accept(s.GetRequiredService<IRepository<Order, OrderId>>().Save(Order.Place(branch, null, InvoiceId.New(), null, [.. items])))));

    private Task<Order.Open> ChangeAsync(OrderId id, Func<Order.Open, Decision<Order.Open>> change) => SaveAsync(async s =>
    {
        var orders = s.GetRequiredService<IRepository<Order, OrderId>>();
        return Accept(orders.Save(change(Assert.IsType<Order.Open>(await orders.FindAsync(id, Ct)))));
    });

    private Task<Order?> FindAsync(OrderId id) => venue.AsSystem(s => s.GetRequiredService<IRepository<Order, OrderId>>().FindAsync(id, Ct));

    private Task<Coupon.Enabled> CouponAsync(string code, BranchId? branch = null, Sessions? sessions = null, Period? period = null, int? maxUses = null) =>
        SaveAsync(s => Task.FromResult(Accept(s.GetRequiredService<IRepository<Coupon, CouponId, CouponRow>>().Save(Coupon.Create(CouponCode.Create(code),
            new Discount(DiscountKind.Percent, 12.5m, Money.Create(30)), branch, sessions ?? new Sessions([], [], []), period ?? new Period(null, null), maxUses)))));

    private Task StockAsync(ItemId item, BranchId branch, int quantity) =>
        SaveAsync(s => Task.FromResult(Accept(s.GetRequiredService<IRepository<Stock, StockId, StockRow>>().Save(Accept(Stock.Open(item, branch)).Receive(quantity, Reason.Create("Delivery"), DateTimeOffset.UtcNow)))));

    private static async Task<string> CodeOf(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString()!;

    [Fact]
    public async Task Entities_are_added_changed_and_removed_in_place()
    {
        var (tea, cake, juice) = (Item("Tea"), Item("Cake"), Item("Juice"));
        var placed = await PlaceAsync(BranchId.New(), tea, cake);

        var changed = await ChangeAsync(placed.Id, order => Accept(Accept(order.SetItem(cake with { Quantity = 0 })).SetItem(juice)).SetItem(tea with { Quantity = 3 }));

        Assert.Equal(2, changed.Version);
        var found = await FindAsync(placed.Id);
        Assert.Equal([("Tea", 3), ("Juice", 1)], found!.Items.Select(i => (i.Name, i.Quantity)));
        Assert.Equal(2, await venue.AsSystem(s => s.GetRequiredService<VenueDb>().Set<OrderItemRow>().CountAsync(r => EF.Property<OrderId>(r, "ParentId") == placed.Id, Ct)));
    }

    [Fact]
    public async Task An_entity_can_leave_and_come_back_in_one_unit_of_work()
    {
        var (tea, cake) = (Item("Tea"), Item("Cake"));
        var placed = await PlaceAsync(BranchId.New(), tea, cake);

        await SaveAsync(async s =>
        {
            var orders = s.GetRequiredService<IRepository<Order, OrderId>>();
            var without = Accept(orders.Save(Assert.IsType<Order.Open>(await orders.FindAsync(placed.Id, Ct)).SetItem(tea with { Quantity = 0 })));
            return Accept(orders.Save(without.SetItem(tea with { Quantity = 7 })));
        });

        Assert.Equal([("Cake", 1), ("Tea", 7)], (await FindAsync(placed.Id))!.Items.Select(i => (i.Name, i.Quantity)));
    }

    [Fact]
    public async Task Changing_only_an_entity_still_conflicts()
    {
        var tea = Item("Tea");
        var placed = await PlaceAsync(BranchId.New(), tea);

        var conflict = await venue.AsSystem(async s =>
        {
            var orders = s.GetRequiredService<IRepository<Order, OrderId>>();
            var mine = Assert.IsType<Order.Open>(await orders.FindAsync(placed.Id, Ct));
            await ChangeAsync(placed.Id, order => order.SetItem(tea with { Quantity = 2 }));
            Accept(orders.Save(mine.SetItem(tea with { Quantity = 5 })));
            return await s.GetRequiredService<IUnitOfWork>().CommitAsync(Ct);
        });

        Assert.Equal(RefusalKind.Conflict, conflict?.Kind);
        Assert.Equal(2, (await FindAsync(placed.Id))!.Items[0].Quantity);
    }

    [Fact]
    public async Task An_entity_that_breaks_a_rule_refuses_the_aggregate()
    {
        Assert.False(Order.Place(BranchId.New(), null, InvoiceId.New(), null, [Item("Tea", quantity: 1001)]).IsAccepted(out _, out var refusal));
        Assert.Equal("item_quantity", refusal.Code);
        Assert.False(Order.Place(BranchId.New(), null, InvoiceId.New(), null, []).IsAccepted(out _, out refusal));
        Assert.Equal("order_empty", refusal.Code);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Two_aggregates_can_have_an_entity_with_the_same_id()
    {
        var tea = Item("Tea");
        var first = await PlaceAsync(BranchId.New(), tea);
        await PlaceAsync(BranchId.New(), tea with { Quantity = 9 });

        Assert.Equal(1, (await FindAsync(first.Id))!.Items[0].Quantity);
    }

    [Fact]
    public async Task A_transition_of_every_state_keeps_the_state()
    {
        var placed = await PlaceAsync(BranchId.New(), Item("Tea"));

        await SaveAsync(async s =>
        {
            var orders = s.GetRequiredService<IRepository<Order, OrderId>>();
            return Accept(orders.Save((await orders.FindAsync(placed.Id, Ct))!.Note("By the window")));
        });

        Assert.Equal("By the window", Assert.IsType<Order.Open>(await FindAsync(placed.Id)).Notes);
    }

    [Fact]
    public async Task A_history_grows_without_being_loaded()
    {
        var (item, branch) = (ItemId.New(), BranchId.New());
        await StockAsync(item, branch, 10);
        for (var i = 0; i < 2; i++)
        {
            await SaveAsync(async s =>
            {
                var stocks = s.GetRequiredService<IRepository<Stock, StockId, StockRow>>();
                var stock = Assert.IsType<Stock>(await stocks.FindAsync(new StockOf(item, branch), Ct));
                // Twice in one unit of work: neither entry may be lost or stored twice.
                var once = Accept(stocks.Save(stock.Take(1, OrderId.New(), DateTimeOffset.UtcNow)));
                return Accept(stocks.Save(once.Take(2, OrderId.New(), DateTimeOffset.UtcNow)));
            });
        }

        var (quantity, movements) = await venue.AsSystem(async s =>
        {
            var row = await s.GetRequiredService<IQueryable<StockRow>>().Where(r => r.Item == item)
                .Select(r => new { r.Quantity, Movements = r.Movements.OrderBy(m => m.Position).Select(m => m.QuantityAfter).ToList() }).SingleAsync(Ct);
            return (row.Quantity, row.Movements);
        });
        Assert.Equal(4, quantity);
        Assert.Equal([10, 9, 7, 6, 4], movements);
    }

    [Fact]
    public async Task Records_inside_records_are_stored()
    {
        var sessions = new Sessions([new DateOnly(2026, 12, 24)], [DayOfWeek.Friday, DayOfWeek.Saturday], [new Hours(new TimeOnly(9, 30), new TimeOnly(12, 0)), new Hours(new TimeOnly(18, 0), new TimeOnly(23, 59))]);
        var period = new Period(new DateTimeOffset(2026, 12, 1, 3, 0, 0, TimeSpan.FromHours(3)), null);
        var created = await CouponAsync("DEEP-1", sessions: sessions, period: period, maxUses: 5);

        var found = Assert.IsType<Coupon.Enabled>(await venue.AsSystem(s => s.GetRequiredService<IRepository<Coupon, CouponId, CouponRow>>().FindAsync(created.Id, Ct)));

        Assert.Equal(sessions, found.Sessions);
        Assert.Equal(period.From, found.Period.From);
        Assert.Equal(new Discount(DiscountKind.Percent, 12.5m, Money.Create(30)), found.Discount);
        Assert.Null(found.Branch);
    }

    [Fact]
    public async Task Each_caller_sees_only_what_is_in_scope()
    {
        var (north, south) = (BranchId.New(), BranchId.New());
        var (ofNorth, ofSouth) = (await PlaceAsync(north, Item("Tea")), await PlaceAsync(south, Item("Tea")));

        // Two callers after each other in one process: the first one's scope must not stick.
        Assert.Equal([ofNorth.Id], await SeenBy($"nora;branch={north}"));
        Assert.Equal([ofSouth.Id], await SeenBy($"sam;branch={south}"));
        Assert.Equal(2, (await SeenBy("mia;role=manager")).Count);
        Assert.Empty(await SeenBy("nobody"));
        Assert.Null(await venue.AsUser($"nora;branch={north}", s => s.GetRequiredService<IRepository<Order, OrderId>>().FindAsync(ofSouth.Id, Ct)));

        Task<List<OrderId>> SeenBy(string user) => venue.AsUser(user, s =>
            s.GetRequiredService<IQueryable<OrderRow>>().Where(r => r.Branch == north || r.Branch == south).OrderBy(r => r.CreatedAt).Select(r => r.Id).ToListAsync(Ct));
    }

    [Fact]
    public async Task What_belongs_to_nobody_is_read_by_all_and_changed_by_some()
    {
        await CouponAsync("SHARED");
        var branch = BranchId.New();

        var (refused, own) = await venue.AsUser($"nora;branch={branch}", async s =>
        {
            var coupons = s.GetRequiredService<IRepository<Coupon, CouponId, CouponRow>>();
            var shared = Assert.IsType<Coupon.Enabled>(await coupons.FindAsync(new CouponWithCode(CouponCode.Create("SHARED")), Ct));
            coupons.Save(shared.Disable()).IsAccepted(out _, out var refusal);
            var mine = Coupon.Create(CouponCode.Create("MINE"), new Discount(DiscountKind.Amount, 5, null), branch, new Sessions([], [], []), new Period(null, null), null);
            var saved = coupons.Save(mine).IsAccepted(out _, out _);
            Assert.Null(await s.GetRequiredService<IUnitOfWork>().CommitAsync(Ct));
            return (refusal, saved);
        });

        Assert.Equal(("coupon_out_of_scope", RefusalKind.Forbidden), (refused!.Code, refused.Kind));
        Assert.True(own);
        Assert.IsType<Coupon.Enabled>(await venue.AsSystem(s => s.GetRequiredService<IRepository<Coupon, CouponId, CouponRow>>().FindAsync(new CouponWithCode(CouponCode.Create("SHARED")), Ct)));
    }

    [Fact]
    public async Task Deleted_aggregates_are_only_found_on_purpose()
    {
        var coupon = await CouponAsync("GONE");
        var manager = venue.As("mia", ("role", "manager"));
        Assert.Equal(HttpStatusCode.NoContent, (await manager.DeleteAsync($"/coupons/{coupon.Id}", Ct)).StatusCode);

        await venue.AsSystem(async s =>
        {
            var rows = s.GetRequiredService<IQueryable<CouponRow>>().Where(r => r.Id == coupon.Id);
            Assert.Null(await s.GetRequiredService<IRepository<Coupon, CouponId, CouponRow>>().FindAsync(new CouponWithCode(coupon.Code), Ct));
            Assert.False(await rows.AnyAsync(Ct));
            Assert.True(await rows.IncludeHidden().AnyAsync(Ct));
            Assert.True(await rows.InState<Coupon.Deleted>().AnyAsync(Ct));
            Assert.False(await rows.InState<Coupon.Enabled>().AnyAsync(Ct));
            return true;
        });
        Assert.Equal(HttpStatusCode.NotFound, (await manager.DeleteAsync($"/coupons/{coupon.Id}", Ct)).StatusCode);
        // An empty body is no body, whatever its type says.
        var nothing = new StringContent("", null, "application/json");
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PostAsync($"/coupons/{coupon.Id}/restore", nothing, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsync($"/coupons/{coupon.Id}/restore", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task Changes_say_who_made_them_and_when()
    {
        var branch = BranchId.New();
        var placed = await PlaceAsync(branch, Item("Tea"));
        var before = await RowAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await venue.As("nora", ("role", "staff"), ("branch", $"{branch}")).PutAsJsonAsync($"/orders/{placed.Id}/notes", new { notes = "Quick" }, Ct)).StatusCode);
        var after = await RowAsync();

        Assert.Null(before.CreatedBy);
        Assert.Equal(before.CreatedAt, after.CreatedAt);
        Assert.Null(after.CreatedBy);
        Assert.Equal("nora", after.UpdatedBy);
        Assert.True(after.UpdatedAt > before.UpdatedAt);

        Task<OrderRow> RowAsync() => venue.AsSystem(s => s.GetRequiredService<IQueryable<OrderRow>>().SingleAsync(r => r.Id == placed.Id, Ct));
    }

    [Fact]
    public async Task Reactions_change_everything_in_one_commit()
    {
        var (branch, tea) = (BranchId.New(), Item("Tea", quantity: 3));
        await StockAsync(tea.Id, branch, 10);
        var coupon = await CouponAsync("ONCE", maxUses: 1);
        var staff = venue.As("nora", ("branch", $"{branch}"));

        var response = await PlaceOver(staff, branch, coupon.Id, tea);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var order = OrderId.Create((await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid());
        Assert.Equal((7, 1, 1), await StateAsync());

        // The coupon refuses after the stock was taken, so nothing of the second order may stay.
        response = await PlaceOver(staff, branch, coupon.Id, tea);
        Assert.Equal("coupon_used_up", await CodeOf(response));
        Assert.Equal((7, 1, 1), await StateAsync());
        response = await PlaceOver(staff, branch, (await CouponAsync("ELSEWHERE", BranchId.New())).Id, tea);
        Assert.Equal("coupon_other_branch", await CodeOf(response));
        Assert.Equal((7, 1, 1), await StateAsync());
        // The coupon is for every branch, so its use is not something she could do herself, but it is still hers.
        Assert.Equal("nora", await venue.AsSystem(s => s.GetRequiredService<IQueryable<CouponRow>>().Where(r => r.Id == coupon.Id).Select(r => r.UpdatedBy).SingleAsync(Ct)));

        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostAsync($"/orders/{order}/cancel", null, Ct)).StatusCode);
        var allowed = venue.As("nora", ("role", "staff"), ("branch", $"{branch}"));
        Assert.Equal(HttpStatusCode.NoContent, (await allowed.PostAsync($"/orders/{order}/cancel", null, Ct)).StatusCode);
        Assert.Equal((10, 1, 1), await StateAsync());

        Task<(int Stock, int Uses, int Orders)> StateAsync() => venue.AsSystem(async s => (
            await s.GetRequiredService<IQueryable<StockRow>>().Where(r => r.Item == tea.Id).Select(r => r.Quantity).SingleAsync(Ct),
            await s.GetRequiredService<IQueryable<RedemptionRow>>().CountAsync(r => r.Coupon == coupon.Id, Ct),
            await s.GetRequiredService<IQueryable<OrderRow>>().CountAsync(r => r.Branch == branch, Ct)));
    }

    private static Task<HttpResponseMessage> PlaceOver(HttpClient client, BranchId branch, CouponId? coupon, params OrderItem[] items) =>
        client.PostAsJsonAsync("/orders", new
        {
            branch = branch.Value, coupon = coupon?.Value,
            items = items.Select(i => new { id = i.Id.Value, name = i.Name, unitPrice = i.UnitPrice.Value, quantity = i.Quantity }),
        }, Ct);

    [Fact]
    public async Task A_caller_cannot_create_out_of_scope_or_send_an_id_twice()
    {
        var (branch, tea) = (BranchId.New(), Item("Tea"));
        await StockAsync(tea.Id, branch, 10);

        var response = await PlaceOver(venue.As("sam", ("branch", $"{BranchId.New()}")), branch, null, tea);
        Assert.Equal((HttpStatusCode.Forbidden, "order_out_of_scope"), (response.StatusCode, await CodeOf(response)));

        response = await PlaceOver(venue.As("nora", ("branch", $"{branch}")), branch, null, tea, tea);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("repeated", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task A_policy_decides_about_the_aggregate_before_its_state_shows()
    {
        var (branch, customer) = (BranchId.New(), CustomerId.New());
        var order = await SaveAsync(s => Task.FromResult(Accept(s.GetRequiredService<IRepository<Order, OrderId>>().Save(
            Order.Place(branch, customer, InvoiceId.New(), null, [Item("Tea")])))));
        await SaveAsync(async s =>
        {
            var orders = s.GetRequiredService<IRepository<Order, OrderId>>();
            return Accept(orders.Save(((Order.Open)(await orders.FindAsync(order.Id, Ct))!).Cancel()));
        });

        var body = new { notes = "Mine" };
        Assert.Equal(HttpStatusCode.Unauthorized, (await venue.Anonymous.PutAsJsonAsync($"/orders/{order.Id}/notes", body, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await venue.As("eve", ("branch", $"{branch}")).PutAsJsonAsync($"/orders/{order.Id}/notes", body, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await venue.As($"{customer}", ("branch", $"{branch}")).PutAsJsonAsync($"/orders/{order.Id}/notes", body, Ct)).StatusCode);
        // It is canceled already, which is none of a stranger's business.
        Assert.Equal(HttpStatusCode.Forbidden, (await venue.As("eve", ("branch", $"{branch}")).PostAsync($"/orders/{order.Id}/cancel", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await venue.As("nora", ("role", "staff"), ("branch", $"{branch}")).PostAsync($"/orders/{order.Id}/cancel", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task A_query_answers_or_refuses()
    {
        await CouponAsync("QUOTE");

        Assert.Equal(12.5m, (await venue.Anonymous.GetFromJsonAsync<JsonElement>("/coupons/quote/quote?total=100", Ct)).GetProperty("off").GetDecimal());
        Assert.Equal(30m, (await venue.Anonymous.GetFromJsonAsync<JsonElement>("/coupons/QUOTE/quote?total=1000", Ct)).GetProperty("off").GetDecimal());
        Assert.Equal(HttpStatusCode.NotFound, (await venue.Anonymous.GetAsync("/coupons/NONE/quote?total=100", Ct)).StatusCode);
    }

    [Fact]
    public void An_adapter_is_one_object() =>
        Assert.Same(venue.Services.GetRequiredService<IInvoicing>(), venue.Services.GetRequiredService<Invoicing>());
}
