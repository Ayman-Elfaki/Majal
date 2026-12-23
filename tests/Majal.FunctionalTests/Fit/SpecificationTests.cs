using System.Linq.Expressions;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Majal.FunctionalTests.Fit;

/// <summary>Aggregates that are loaded by what is in them instead of by their id.</summary>
public abstract class SpecificationTests(VenueApp venue)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly BranchId _branch = BranchId.New();

    private readonly HttpClient _manager = venue.As("mia", ("role", "manager"));

    private Task<List<TabId>> GivenAsync(params Decision<Tab.Open>[] tabs) => GivenAsync<Tab.Open>(tabs);

    private Task<List<TabId>> GivenAsync<TState>(params Decision<TState>[] tabs)
        where TState : Tab => venue.AsSystem(async s =>
    {
        var ids = tabs.Select(tab => s.GetRequiredService<IRepository<Tab>>().Save(tab).IsAccepted(out var saved, out _) ? saved.Id : throw new InvalidOperationException()).ToList();
        Assert.Null(await s.GetRequiredService<IUnitOfWork>().CommitAsync(Ct));
        return ids;
    });

    /// <summary>An id says when it was made to the millisecond, so those that have an order need some time between them.</summary>
    private async Task<List<TabId>> InTurnAsync(params string[] guests)
    {
        var tabs = new List<Decision<Tab.Open>>();
        foreach (var guest in guests)
        {
            tabs.Add(Open(guest));
            await Task.Delay(5, Ct);
        }

        return await GivenAsync([.. tabs]);
    }

    private Decision<Tab.Open> Open(string guest) => Tab.For(_branch, GuestName.Create(guest));

    private static T Accept<T>(Decision<T> decision)
        where T : class => decision.IsAccepted(out var state, out _) ? state : throw new InvalidOperationException();

    private object Of(string guest, long? version = null) => new { branch = _branch, guest, version };

    private static async Task<(HttpStatusCode Status, string? Code)> AnswerOf(Task<HttpResponseMessage> sent)
    {
        using var response = await sent;
        return (response.StatusCode, response.IsSuccessStatusCode ? null : (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
    }

    private Task<(HttpStatusCode Status, string? Code)> AddRoundAsync(HttpClient client, string guest, long? version = null) =>
        AnswerOf(client.PostAsJsonAsync("/tabs/rounds", Of(guest, version), Ct));

    private Task<T> WithTabsAsync<T>(Func<IRepository<Tab>, Task<T>> work) => venue.AsSystem(s => work(s.GetRequiredService<IRepository<Tab>>()));

    private Task<Tab?> FindAsync(TabId id) => WithTabsAsync(tabs => tabs.FindAsync(id, Ct));

    [Fact]
    public async Task The_one_in_the_state_is_loaded_next_to_others()
    {
        await GivenAsync(Accept(Open("Ann")).Settle(), Accept(Open("Ann")).Settle());
        var ids = await GivenAsync(Open("Ann"), Open("Ben"));

        Assert.Equal((HttpStatusCode.NoContent, null), await AddRoundAsync(_manager, "Ann"));

        Assert.Equal(2, (await FindAsync(ids[0]))!.Rounds);
        Assert.Equal(1, (await FindAsync(ids[1]))!.Rounds);
    }

    [Fact]
    public async Task A_miss_says_whether_there_is_one_in_another_state()
    {
        await GivenAsync(Accept(Open("Ann")).Settle());
        await GivenAsync(Accept(Open("Gone")).Void());

        Assert.Equal((HttpStatusCode.Conflict, "tab_not_open"), await AddRoundAsync(_manager, "Ann"));
        Assert.Equal((HttpStatusCode.NotFound, "tab_not_found"), await AddRoundAsync(_manager, "Ben"));
        // That a hidden one exists is nobody's business.
        Assert.Equal((HttpStatusCode.NotFound, "tab_not_found"), await AddRoundAsync(_manager, "Gone"));
        Assert.Equal((HttpStatusCode.NotFound, "tab_not_found"), await AnswerOf(_manager.GetAsync($"/tabs?branch={_branch}&guest=Gone", Ct)));
        Assert.Equal(HttpStatusCode.OK, (await _manager.GetAsync($"/tabs?branch={_branch}&guest=Ann", Ct)).StatusCode);
    }

    [Fact]
    public async Task An_optional_one_is_null_instead()
    {
        await GivenAsync(Accept(Open("Ann")).Settle());

        var first = await RoundAsync();
        var second = await RoundAsync();

        Assert.Equal((HttpStatusCode.Created, 1), (first.Status, first.Tab.Rounds));
        Assert.Equal((HttpStatusCode.OK, 2), (second.Status, second.Tab.Rounds));
        Assert.Equal(first.Tab.Id, second.Tab.Id);

        async Task<(HttpStatusCode Status, TabView Tab)> RoundAsync()
        {
            var response = await _manager.PostAsJsonAsync("/tabs", Of("Ann"), Ct);
            return (response.StatusCode, (await response.Content.ReadFromJsonAsync<TabView>(Ct))!);
        }
    }

    [Fact]
    public async Task A_new_one_is_announced_although_another_was_loaded()
    {
        var ids = await GivenAsync(Open("Ann"));

        var response = await _manager.PostAsync($"/tabs/{ids[0]}/restart", null, Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<CreatedId<TabId>>(Ct))!.Id;
        Assert.NotEqual(ids[0], created);
        Assert.IsType<Tab.Settled>(await FindAsync(ids[0]));
        Assert.IsType<Tab.Open>(await FindAsync(created));
    }

    [Fact]
    public async Task Several_in_the_state_are_a_mistake()
    {
        await GivenAsync(Accept(Open("Ann")).Settle(), Accept(Open("Ann")).Settle());

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => WithTabsAsync(tabs => tabs.FindAsync(new TabOf(_branch, GuestName.Create("Ann")), Ct)));

        Assert.Equal("TabOf has to mean one tab, but several match.", error.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _manager.GetAsync($"/tabs?branch={_branch}&guest=Ann", Ct));
    }

    [Fact]
    public async Task Policies_and_versions_are_checked_before_the_state()
    {
        var staff = venue.As("nora", ("branch", _branch.ToString()));
        await GivenAsync(Open("Regular Rob"), Open("Ann"));
        await GivenAsync(Accept(Open("Regular Sue")).Settle());

        Assert.Equal(HttpStatusCode.Forbidden, (await AddRoundAsync(staff, "Regular Rob")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await AddRoundAsync(staff, "Regular Sue")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await AddRoundAsync(_manager, "Regular Rob", 1)).Status);
        Assert.Equal((HttpStatusCode.Conflict, "concurrency"), await AddRoundAsync(_manager, "Regular Rob", 1));
        Assert.Equal(HttpStatusCode.NoContent, (await AddRoundAsync(staff, "Ann")).Status);
    }

    [Fact]
    public async Task Only_what_is_in_scope_is_found()
    {
        await GivenAsync(Open("Ann"));

        Assert.Equal((HttpStatusCode.NotFound, "tab_not_found"), await AddRoundAsync(venue.As("nora", ("branch", BranchId.New().ToString())), "Ann"));
    }

    [Fact]
    public async Task A_hidden_state_is_found_by_who_asks_for_it()
    {
        await GivenAsync(Accept(Open("Ann")).Void());

        Assert.Equal(HttpStatusCode.NoContent, (await AnswerOf(_manager.PostAsJsonAsync("/tabs/restore", Of("Ann"), Ct))).Status);
        Assert.Equal((HttpStatusCode.Conflict, "tab_not_voided"), await AnswerOf(_manager.PostAsJsonAsync("/tabs/restore", Of("Ann"), Ct)));
        Assert.Equal((HttpStatusCode.NotFound, "tab_not_found"), await AnswerOf(_manager.PostAsJsonAsync("/tabs/restore", Of("Ben"), Ct)));
    }

    [Fact]
    public async Task The_caller_and_the_clock_come_from_the_running_feature()
    {
        var name = $"guest-{Guid.NewGuid():N}";
        var ids = await GivenAsync(Open(name));

        var own = await venue.As(name, ("branch", _branch.ToString())).GetFromJsonAsync<TabView>("/tabs/mine", Ct);

        Assert.Equal(ids[0], own!.Id);
        Assert.Equal((HttpStatusCode.NotFound, "tab_not_found"), await AnswerOf(venue.As("nobody-else", ("branch", _branch.ToString())).GetAsync("/tabs/mine", Ct)));
    }

    [Fact]
    public async Task A_list_has_all_in_the_state_or_is_refused()
    {
        var ids = await InTurnAsync("A", "B", "C");
        await GivenAsync(Accept(Open("E")).Settle());
        await GivenAsync(Accept(Open("F")).Void());

        Assert.Equal([ids[1], ids[2]], await _manager.GetFromJsonAsync<List<TabId>>($"/tabs/{ids[0]}/others?branch={_branch}", Ct));
        Assert.Empty((await _manager.GetFromJsonAsync<List<TabId>>($"/tabs/{ids[0]}/others?branch={BranchId.New()}", Ct))!);

        await GivenAsync(Open("D"));

        Assert.Equal((HttpStatusCode.Conflict, "tab_too_many"), await AnswerOf(_manager.GetAsync($"/tabs/{ids[0]}/others?branch={_branch}", Ct)));
    }

    [Fact]
    public async Task A_batch_says_whether_there_are_more()
    {
        var ids = await InTurnAsync("A", "B", "C");

        await WithTabsAsync(async tabs =>
        {
            var (two, three) = (await tabs.ListAsync(new TabsAt(_branch), 2, Ct), await tabs.ListAsync(new TabsAt(_branch), 3, Ct));
            Assert.Equal((true, false), (two.HasMore, three.HasMore));
            Assert.Equal([ids[0], ids[1]], two.Select(t => t.Id));
            Assert.False((await tabs.ListAsync(new TabsAt(_branch), int.MaxValue, Ct)).HasMore);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => tabs.ListAsync(new TabsAt(_branch), 0, Ct));
            return true;
        });
    }

    [Fact]
    public async Task One_that_the_caller_may_not_use_refuses_the_list()
    {
        var staff = venue.As("nora", ("branch", _branch.ToString()));
        var ids = await GivenAsync(Open("Ann"), Open("Ben"));
        Assert.Single((await staff.GetFromJsonAsync<List<TabId>>($"/tabs/{ids[0]}/others?branch={_branch}", Ct))!);

        await GivenAsync(Open("Regular Rob"));

        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync($"/tabs/{ids[0]}/others?branch={_branch}", Ct)).StatusCode);
        Assert.Equal(2, (await _manager.GetFromJsonAsync<List<TabId>>($"/tabs/{ids[0]}/others?branch={_branch}", Ct))!.Count);
    }

    [Fact]
    public async Task A_job_takes_all_in_turns()
    {
        var ids = await InTurnAsync("A", "B", "C");

        Assert.Equal(HttpStatusCode.NoContent, (await _manager.PostAsJsonAsync("/tabs/settle", new { branch = _branch }, Ct)).StatusCode);

        for (var i = 0; await FindAsync(ids[2]) is Tab.Open; i++)
        {
            Assert.True(i < 100, "The job did not run.");
            await Task.Delay(100, Ct);
        }

        Assert.All(await Task.WhenAll(ids.Select(FindAsync)), tab => Assert.IsType<Tab.Settled>(tab));
    }

    [Fact]
    public async Task A_reaction_loads_by_what_its_event_says()
    {
        var ids = await GivenAsync(Open("A"), Open("B"));

        foreach (var id in ids) Assert.Equal(HttpStatusCode.NoContent, (await _manager.PostAsync($"/tabs/{id}/void", null, Ct)).StatusCode);

        Assert.Equal([2], await venue.AsSystem(s => s.GetRequiredService<IQueryable<TallyRow>>().Where(new TallyOf(_branch)).Select(row => row.Voided).ToListAsync(Ct)));
    }

    [Fact]
    public async Task Reactions_in_one_commit_find_what_the_first_one_started()
    {
        await GivenAsync(Open("A"), Open("B"), Open("C"));

        Assert.Equal(HttpStatusCode.NoContent, (await _manager.PostAsJsonAsync("/tabs/void", new { branch = _branch }, Ct)).StatusCode);

        Assert.Equal([3], await venue.AsSystem(s => s.GetRequiredService<IQueryable<TallyRow>>().Where(new TallyOf(_branch)).Select(row => row.Voided).ToListAsync(Ct)));
    }

    [Fact]
    public async Task A_repository_and_a_query_find_hidden_ones_only_on_purpose()
    {
        await GivenAsync(Open("A"));
        await GivenAsync(Accept(Open("B")).Void());
        var (gone, all) = (new TabOf(_branch, GuestName.Create("B")), new TabsAt(_branch));

        await venue.AsSystem(async s =>
        {
            var tabs = s.GetRequiredService<IRepository<Tab>>();
            Assert.Null(await tabs.FindAsync(gone, Ct));
            Assert.IsType<Tab.Voided>(await tabs.FindAsync(gone, includeHidden: true, Ct));
            Assert.Single(await tabs.ListAsync(all, 10, Ct));
            Assert.Equal(2, (await tabs.ListAsync(all, 10, includeHidden: true, Ct)).Count);
            var rows = s.GetRequiredService<IQueryable<TabRow>>();
            Assert.Equal(1, await rows.Where(all).CountAsync(Ct));
            Assert.Equal(2, await rows.IncludeHidden().Where(all).CountAsync(Ct));
            return true;
        });
    }

    [Fact]
    public async Task Its_values_are_parameters_so_one_query_serves_them_all()
    {
        var (first, second) = (await CommandAsync("Ann"), await CommandAsync("Ben"));

        Assert.Equal(first, second);
        Assert.DoesNotContain("Ann", first);

        Task<string> CommandAsync(string guest) => venue.AsSystem(s =>
        {
            using var command = s.GetRequiredService<IQueryable<TabRow>>().Where(new TabOf(BranchId.New(), GuestName.Create(guest))).CreateDbCommand();
            return Task.FromResult(command.CommandText);
        });
    }

    [Fact]
    public async Task What_this_unit_of_work_has_saved_is_found_as_it_is_now()
    {
        var ids = await InTurnAsync("Ann", "Ben", "Cid");

        await venue.AsSystem(async s =>
        {
            var tabs = s.GetRequiredService<IRepository<Tab>>();
            var (ann, all) = (new TabOf(_branch, GuestName.Create("Ann")), new TabsAt(_branch));
            _ = tabs.Save(((Tab.Open)(await tabs.FindAsync(ann, Ct))!).AddRound());
            _ = tabs.Save(((Tab.Open)(await tabs.FindAsync(ids[1], Ct))!).Void());
            var started = Accept(tabs.Save(Open("New")));

            Assert.Equal(2, (await tabs.FindAsync(ann, Ct))!.Rounds);
            Assert.Equal(started, await tabs.FindAsync(new TabOf(_branch, GuestName.Create("New")), Ct));
            // The voided one is hidden by now, and the new one is the youngest.
            Assert.Equal([ids[0], ids[2], started.Id], (await tabs.ListAsync(all, 10, Ct)).Select(t => t.Id));
            Assert.Equal([ids[0], ids[1], ids[2], started.Id], (await tabs.ListAsync(all, 10, includeHidden: true, Ct)).Select(t => t.Id));
            var two = await tabs.ListAsync(all, 2, Ct);
            Assert.Equal((2, true), (two.Count, two.HasMore));
            // A query is about the database.
            Assert.Equal(3, await s.GetRequiredService<IQueryable<TabRow>>().Where(all).CountAsync(Ct));
            _ = tabs.Save(Open("New"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => tabs.FindAsync(new TabOf(_branch, GuestName.Create("New")), Ct));
            return true;
        });
    }

    [Fact]
    public async Task What_somebody_else_saved_in_this_unit_of_work_stays_out_of_scope() => await venue.AsSystem(async s =>
    {
        var tabs = s.GetRequiredService<IRepository<Tab>>();
        _ = tabs.Save(Open("Ann"));
        Assert.Single(await tabs.ListAsync(new TabsAt(_branch), 10, Ct));

        s.ActAs(VenueApp.User($"nora;branch={BranchId.New()}"));

        Assert.Empty(await tabs.ListAsync(new TabsAt(_branch), 10, Ct));
        return true;
    });

    private sealed record Such<TRow>(Expression<Func<TRow, bool>> Where) : ISpecification<TRow>
        where TRow : class, IRow;

    /// <summary>The same condition, before the commit and after it: the first is checked here, the second by the database.</summary>
    private async Task SameAsync<TAggregate, TId, TRow>(Func<IRepository<TAggregate>, Task> change, params Expression<Func<TRow, bool>>[] conditions)
        where TAggregate : class, IAggregate<TId>, IStoredAs<TRow>
        where TId : notnull
        where TRow : class, IRow
    {
        var before = new List<string>();
        await venue.AsSystem(async s =>
        {
            var repository = s.GetRequiredService<IRepository<TAggregate>>();
            await change(repository);
            foreach (var condition in conditions) before.Add($"{condition}: {string.Join(", ", (await repository.ListAsync(new Such<TRow>(condition), 100, Ct)).Select(a => a.Id))}");
            Assert.Null(await s.GetRequiredService<IUnitOfWork>().CommitAsync(Ct));
            return true;
        });
        var after = new List<string>();
        await venue.AsSystem(async s =>
        {
            var repository = s.GetRequiredService<IRepository<TAggregate>>();
            foreach (var condition in conditions) after.Add($"{condition}: {string.Join(", ", (await repository.ListAsync(new Such<TRow>(condition), 100, Ct)).Select(a => a.Id))}");
            return true;
        });
        Assert.Equal(after, before);
        // Neither all nor none, or it would show nothing.
        Assert.True(before.Select(b => b[(b.LastIndexOf(':') + 1)..]).Distinct().Count() > 1);
    }

    /// <summary>A feature may ask a service to do what it would do itself, so the caller must not be able to tell.</summary>
    [Fact]
    public async Task A_service_that_changes_an_aggregate_is_refused_as_a_feature_is()
    {
        var elsewhere = BranchId.New();
        var ids = await GivenAsync(Open("Ann"), Open("Ben"), Open("Cid"), Tab.For(elsewhere, GuestName.Create("Dan")));
        Assert.Null(await ChangeAsync(ids[1], (Tab.Open tab) => tab.Settle()));
        Assert.Null(await ChangeAsync(ids[2], (Tab.Open tab) => tab.Void()));
        var waiter = venue.As("nora", ("branch", _branch.ToString()));

        foreach (var (id, status, code) in new[]
                 {
                     (TabId.New(), HttpStatusCode.NotFound, "tab_not_found"), (ids[1], HttpStatusCode.Conflict, "tab_not_open"),
                     (ids[2], HttpStatusCode.NotFound, "tab_not_found"), (ids[3], HttpStatusCode.NotFound, "tab_not_found"),
                 })
        {
            var refusal = await ChangeAsync(id, (Tab.Open tab) => tab.Void());
            Assert.Equal((status, code), await AnswerOf(waiter.PostAsync($"/tabs/{id}/void", null, Ct)));
            Assert.Equal((code, status == HttpStatusCode.NotFound ? RefusalKind.NotFound : RefusalKind.Conflict), (refusal!.Code, refusal.Kind));
        }

        // A hidden one is there for who asks for its very state, and any state will do when it is the aggregate that is asked for.
        Assert.Null(await ChangeAsync(ids[2], (Tab.Voided tab) => tab.Restore()));
        Assert.Null(await ChangeAsync(ids[0], (Tab tab) => tab is Tab.Open open ? open.AddRound() : new Refused("no", "No.")));
        Assert.Equal("no", (await ChangeAsync(ids[1], (Tab tab) => tab is Tab.Open open ? open.AddRound() : new Refused("no", "No.")))!.Code);
        Assert.IsType<Tab.Open>(await FindAsync(ids[2]));
        Assert.Equal(2, (await FindAsync(ids[0]))!.Rounds);

        Task<Refused?> ChangeAsync<TState, TNext>(TabId id, Func<TState, Decision<TNext>> change)
            where TState : Tab
            where TNext : Tab => venue.AsUser($"nora;branch={_branch}", async s =>
                await s.GetRequiredService<IRepository<Tab>>().ChangeAsync(id, change, Ct) ?? await s.GetRequiredService<IUnitOfWork>().CommitAsync(Ct));
    }

    [Fact]
    public async Task A_condition_means_the_same_before_the_commit_as_in_the_database()
    {
        var (branch, customer, tea) = (_branch, CustomerId.New(), ItemId.New());
        var start = DateTimeOffset.UtcNow.AddMinutes(-1);
        OrderItem Item(string name, decimal price, int quantity) => new(name == "Tea" ? tea : ItemId.New(), name, Money.Create(price), quantity);
        string[] names = ["Tea", "Cake"];
        CustomerId[] customers = [customer];
        List<CustomerId?> listed = [customer, null];
        int? none = null;

        await SameAsync<Order, OrderId, OrderRow>(orders =>
        {
            _ = orders.Save(Accept(orders.Save(Order.Place(branch, customer, InvoiceId.New(), null, [Item("Tea", 3, 2)]))).Note("By the window"));
            _ = orders.Save(Accept(orders.Save(Order.Place(branch, null, InvoiceId.New(), CouponId.New(), [Item("Cake", 8, 1), Item("Tea", 3, 1)]))).MarkPaid());
            _ = orders.Save(Order.Place(branch, CustomerId.New(), InvoiceId.New(), null, [Item("Juice", 5, 4)]));
            return Task.CompletedTask;
        },
            row => row.Branch == branch,
            row => row.Branch == branch && row.State == "paid",
            row => row.Branch == branch && row.Customer == customer,
            row => row.Branch == branch && row.Customer != customer,
            row => row.Branch == branch && row.Customer == null,
            row => row.Branch == branch && row.Customer != null && row.Customer.Value == customer,
            row => row.Branch == branch && row.Customer.HasValue,
            row => row.Branch == branch && !(row.Customer == customer),
            row => row.Branch == branch && row.Notes == "By the window",
            row => row.Branch == branch && row.Notes != "By the window",
            row => row.Branch == branch && row.Notes!.Contains("window"),
            row => row.Branch == branch && !row.Notes!.Contains("window"),
            row => row.Branch == branch && !row.Notes!.StartsWith("By"),
            row => row.Branch == branch && (row.Notes!.StartsWith("By") || row.State == "paid"),
            row => row.Branch == branch && row.Notes!.Length > 3,
            row => row.Branch == branch && !(row.Notes!.Length > 3),
            row => row.Branch == branch && (row.Notes ?? "none") == "none",
            row => row.Branch == branch && row.Notes!.ToUpper() == "BY THE WINDOW",
            row => row.Branch == branch && string.IsNullOrEmpty(row.Notes),
            row => row.Branch == branch && (row.Notes == null ? row.Version > 1 : row.Version > 5),
            row => row.Branch == branch && row.Items.Any(i => i.Id == tea),
            row => row.Branch == branch && row.Items.All(i => i.Quantity > 1),
            row => row.Branch == branch && row.Items.Count == 2,
            row => row.Branch == branch && row.Items.Sum(i => i.UnitPrice.Value * i.Quantity) > 10,
            row => row.Branch == branch && row.Items.Any(i => names.Contains(i.Name) && i.UnitPrice.Value >= 8),
            row => row.Branch == branch && names.Contains(row.State) == false && row.Version == 1,
            row => row.Branch == branch && customers.Contains(row.Customer!.Value),
            row => row.Branch == branch && !customers.Contains(row.Customer!.Value),
            row => row.Branch == branch && listed.Contains(row.Customer),
            row => row.Branch == branch && row.Items.Count > none,
            row => row.Branch == branch && row.CreatedAt > start && row.UpdatedAt > start,
            row => row.Branch == branch && row.CreatedAt < start,
            row => row.Branch == branch && row.CreatedBy == null);
    }

    [Fact]
    public async Task Values_inside_values_mean_the_same_too()
    {
        var mark = $"S{Guid.NewGuid():N}"[..8].ToUpperInvariant();
        var day = new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

        await SameAsync<Coupon, CouponId, CouponRow>(coupons =>
        {
            _ = coupons.Save(Coupon.Create(CouponCode.Create($"{mark}-A"), new Discount(DiscountKind.Percent, 10, Money.Create(30)), null, new Sessions([], [], []), new Period(day, null), 5));
            _ = coupons.Save(Coupon.Create(CouponCode.Create($"{mark}-B"), new Discount(DiscountKind.Amount, 25, null), _branch, new Sessions([], [], []), new Period(null, day), null));
            return Task.CompletedTask;
        },
            row => row.Code.Value.StartsWith(mark),
            row => row.Code.Value.StartsWith(mark) && row.Discount.Kind == DiscountKind.Percent,
            row => row.Code.Value.StartsWith(mark) && row.Discount.AtMost!.Value > 20,
            row => row.Code.Value.StartsWith(mark) && !(row.Discount.AtMost!.Value > 40),
            row => row.Code.Value.StartsWith(mark) && row.Discount.AtMost == null,
            row => row.Code.Value.StartsWith(mark) && row.Uses < row.MaxUses,
            row => row.Code.Value.StartsWith(mark) && !(row.Uses >= row.MaxUses),
            row => row.Code.Value.StartsWith(mark) && (row.MaxUses ?? 100) - row.Uses > 50,
            row => row.Code.Value.StartsWith(mark) && row.Period.From <= day,
            row => row.Code.Value.StartsWith(mark) && (row.Period.To == null || row.Period.To > day),
            row => row.Code.Value.StartsWith(mark) && row.Branch == _branch);
    }

    [Fact]
    public async Task A_history_is_read_when_the_condition_is_about_it()
    {
        var (item, now) = (ItemId.New(), DateTimeOffset.UtcNow);
        Assert.Null(await venue.AsSystem(async s =>
        {
            _ = s.GetRequiredService<IRepository<Stock>>().Save(Accept(Stock.Open(item, _branch)).Receive(10, Reason.Create("Delivery"), now));
            return await s.GetRequiredService<IUnitOfWork>().CommitAsync(Ct);
        }));

        await SameAsync<Stock, StockId, StockRow>(async stocks =>
        {
            var stock = (await stocks.FindAsync(new StockOf(item, _branch), Ct))!;
            stock = Accept(stocks.Save(stock.Take(1, OrderId.New(), now)));
            // Once it is loaded, the next entries still have to be stored once.
            stock = (await stocks.FindAsync(new Such<StockRow>(row => row.Item == item && row.Movements.Any(m => m.QuantityAfter == 10)), Ct))!;
            _ = stocks.Save(stock.Take(2, OrderId.New(), now));
        },
            row => row.Item == item && row.Movements.Count == 3,
            row => row.Item == item && row.Movements.Count == 2,
            row => row.Item == item && row.Movements.Any(m => m.Kind == MovementKind.Receive),
            row => row.Item == item && row.Movements.Any(m => m.QuantityAfter == 7) && row.Quantity == 7);

        Assert.Equal([10, 9, 7], await venue.AsSystem(s => s.GetRequiredService<IQueryable<StockRow>>().Where(r => r.Item == item).SelectMany(r => r.Movements).OrderBy(m => m.Position).Select(m => m.QuantityAfter).ToListAsync(Ct)));
    }

    [Fact]
    public async Task What_only_the_database_can_do_fails_out_loud()
    {
        var like = new Such<TabRow>(row => row.Branch == _branch && EF.Functions.Like(row.Guest.Value, "A%"));
        await GivenAsync(Open("Ann"));

        await WithTabsAsync(async tabs =>
        {
            Assert.Single(await tabs.ListAsync(like, 10, Ct));
            _ = tabs.Save(Open("Abe"));

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => tabs.ListAsync(like, 10, Ct));

            Assert.StartsWith("Such`1 cannot be checked on a changed 'tab' before the commit", error.Message);
            return true;
        });
    }
}

public sealed class SqliteSpecificationTests(SqliteVenue venue) : SpecificationTests(venue), IClassFixture<SqliteVenue>;

public sealed class PostgresSpecificationTests(PostgresVenue venue) : SpecificationTests(venue), IClassFixture<PostgresVenue>;
