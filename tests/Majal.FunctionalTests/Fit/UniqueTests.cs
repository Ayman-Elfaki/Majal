using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Majal.FunctionalTests.Fit;

/// <summary>What may be there only once, also when several ask for it at the same moment.</summary>
public abstract class UniqueTests(VenueApp venue)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly BranchId _branch = BranchId.New();

    private readonly HttpClient _manager = venue.As("mia", ("role", "manager"));

    private Decision<Tab.Open> Open(string guest) => Tab.For(_branch, GuestName.Create(guest));

    private static T Accept<T>(Decision<T> decision)
        where T : class => decision.IsAccepted(out var state, out _) ? state : throw new InvalidOperationException();

    /// <summary>Saves something in a unit of work of its own, and says what became of it.</summary>
    private Task<string?> TryAsync(Func<IServiceProvider, Task> save) => venue.AsSystem(s => CommitAsync(s, save));

    private static async Task<string?> CommitAsync(IServiceProvider services, Func<IServiceProvider, Task> save)
    {
        await save(services);
        return (await services.GetRequiredService<IUnitOfWork>().CommitAsync(Ct))?.Code;
    }

    private static Task SaveAsync<TState>(IServiceProvider services, params Decision<TState>[] tabs)
        where TState : Tab
    {
        foreach (var tab in tabs) Accept(services.GetRequiredService<IRepository<Tab, TabId>>().Save(tab));
        return Task.CompletedTask;
    }

    private Task<int> OpenTabsAsync() => venue.AsSystem(s => s.GetRequiredService<IQueryable<TabRow>>().CountAsync(t => t.Branch == _branch && t.State == "open", Ct));

    [Fact]
    public async Task Whoever_commits_second_is_refused()
    {
        var ann = new TabOf(_branch, GuestName.Create("Ann"));

        Assert.Equal("tab_exists", await TryAsync(async second =>
        {
            Assert.Null(await second.GetRequiredService<IRepository<Tab, TabId, TabRow>>().FindAsync(ann, Ct));
            Assert.Null(await TryAsync(async first =>
            {
                Assert.Null(await first.GetRequiredService<IRepository<Tab, TabId, TabRow>>().FindAsync(ann, Ct));
                await SaveAsync(first, Open("Ann"));
            }));
            await SaveAsync(second, Open("Ann"));
        }));
        Assert.Equal(1, await OpenTabsAsync());
    }

    [Fact]
    public async Task Requests_at_the_same_moment_open_one_tab()
    {
        var answers = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Task.Run(() => _manager.PostAsJsonAsync("/tabs", new { branch = _branch, guest = "Ann" }, Ct), Ct)));

        Assert.Equal(1, await OpenTabsAsync());
        Assert.Single(answers, a => a.StatusCode == HttpStatusCode.Created);
        Assert.All(answers, a => Assert.True(a.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK or HttpStatusCode.Conflict, a.StatusCode.ToString()));
        // Every round that was confirmed counts, and no other.
        var rounds = await venue.AsSystem(s => s.GetRequiredService<IQueryable<TabRow>>().Where(t => t.Branch == _branch).SumAsync(t => t.Rounds, Ct));
        Assert.Equal(answers.Count(a => a.IsSuccessStatusCode), rounds);
        // Whoever lost only has to ask again.
        Assert.Equal(HttpStatusCode.OK, (await _manager.PostAsJsonAsync("/tabs", new { branch = _branch, guest = "Ann" }, Ct)).StatusCode);
    }

    [Fact]
    public async Task Reactions_at_the_same_moment_start_one_tally()
    {
        TabId[] ids = [.. Enumerable.Range(0, 6).Select(_ => TabId.New())];
        await TryAsync(async s =>
        {
            for (var i = 0; i < ids.Length; i++)
            {
                var tab = Accept(s.GetRequiredService<IRepository<Tab, TabId>>().Save(Open($"Guest {i}")));
                ids[i] = tab.Id;
            }

            await Task.CompletedTask;
        });

        await Task.WhenAll(ids.Select(id => Task.Run(async () =>
        {
            for (var attempt = 0; attempt < 50; attempt++)
            {
                var status = (await _manager.PostAsync($"/tabs/{id}/void", null, Ct)).StatusCode;
                if (status == HttpStatusCode.NoContent) return;
                // A refused reaction undoes the void as well, so it can be asked for again.
                Assert.Equal(HttpStatusCode.Conflict, status);
            }

            Assert.Fail("It never came through.");
        }, Ct)));

        Assert.Equal([6], await venue.AsSystem(s => s.GetRequiredService<IQueryable<TallyRow>>().Where(new TallyOf(_branch)).Select(t => t.Voided).ToListAsync(Ct)));
    }

    [Fact]
    public async Task Going_back_to_a_state_counts_as_well()
    {
        Assert.Null(await TryAsync(s => SaveAsync(s, Accept(Open("Ann")).Void())));
        Assert.Null(await TryAsync(s => SaveAsync(s, Open("Ann"))));

        var response = await _manager.PostAsJsonAsync("/tabs/restore", new { branch = _branch, guest = "Ann" }, Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("tab_exists", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Two_in_one_commit_are_refused()
    {
        Assert.Equal("tab_exists", await TryAsync(s => SaveAsync(s, Open("Ann"), Open("Ann"))));
        Assert.Equal(0, await OpenTabsAsync());
    }

    [Fact]
    public async Task Several_different_ones_can_come_in_one_commit()
    {
        Assert.Null(await TryAsync(s => SaveAsync(s, Open("Ann"), Open("Ben"))));
        Assert.Null(await TryAsync(s =>
        {
            var tallies = s.GetRequiredService<IRepository<Tally, TallyId>>();
            foreach (var branch in new[] { BranchId.New(), BranchId.New() }) Accept(tallies.Save(Tally.First(branch)));
            return Task.CompletedTask;
        }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task One_can_take_the_place_of_another_in_one_commit(bool leavesFirst)
    {
        var (leaving, coming) = (TabId.New(), TabId.New());
        await AddAsync(leavesFirst);
        await Task.Delay(5, Ct);
        await AddAsync(!leavesFirst);

        Assert.Null(await TryAsync(async s =>
        {
            var tabs = s.GetRequiredService<IRepository<Tab, TabId>>();
            Accept(tabs.Save(((Tab.Voided)(await tabs.FindAsync(coming, Ct))!).Restore()));
            Accept(tabs.Save(((Tab.Open)(await tabs.FindAsync(leaving, Ct))!).Settle()));
        }));
        Assert.Equal(1, await OpenTabsAsync());

        Task AddAsync(bool isLeaving) => TryAsync(s =>
        {
            var tabs = s.GetRequiredService<IRepository<Tab, TabId>>();
            if (isLeaving) leaving = Accept(tabs.Save(Open("Ann"))).Id;
            else coming = Accept(tabs.Save(Accept(Open("Ann")).Void())).Id;
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task A_new_one_can_take_the_place_of_another_in_one_commit()
    {
        // The id of the new one is the older one, so nothing but the rule puts it last.
        var coming = Open("Ann");
        await Task.Delay(5, Ct);
        await TryAsync(s => SaveAsync(s, Open("Ann")));

        Assert.Null(await TryAsync(async s =>
        {
            await SaveAsync(s, coming);
            var tabs = s.GetRequiredService<IRepository<Tab, TabId, TabRow>>();
            var leaving = (await tabs.ListAsync(new TabsAt(_branch), 10, Ct)).Single(t => t.Id != Accept(coming).Id);
            await SaveAsync(s, ((Tab.Open)leaving).Settle());
        }));
        Assert.Equal(1, await OpenTabsAsync());
    }

    private static Decision<Coupon.Enabled> Coupon(string code, BranchId? branch) =>
        Fit.Coupon.Create(CouponCode.Create(code), new Discount(DiscountKind.Percent, 10, null), branch, new Sessions([], [], []), new Period(null, null), null);

    [Fact]
    public async Task What_a_caller_cannot_see_is_taken_too()
    {
        var code = $"C{Guid.NewGuid():N}"[..9];
        Assert.Null(await TryAsync(s => SaveCouponAsync(s, Coupon(code, BranchId.New()))));

        Assert.Equal("coupon_exists", await venue.AsUser($"nora;branch={_branch}", s => CommitAsync(s, s => SaveCouponAsync(s, Coupon(code, _branch)))));
    }

    [Fact]
    public async Task A_hidden_one_is_not_in_the_way()
    {
        var code = $"C{Guid.NewGuid():N}"[..9];
        Assert.Null(await TryAsync(s => SaveCouponAsync(s, Accept(Coupon(code, _branch)).Delete())));
        Assert.Null(await TryAsync(s => SaveCouponAsync(s, Accept(Coupon(code, _branch)).Delete())));
        // Enabled and disabled are under one rule.
        Assert.Null(await TryAsync(s => SaveCouponAsync(s, Accept(Coupon(code, _branch)).Disable())));
        Assert.Equal("coupon_exists", await TryAsync(s => SaveCouponAsync(s, Coupon(code, _branch))));
    }

    private static Task SaveCouponAsync<TState>(IServiceProvider services, Decision<TState> coupon)
        where TState : Coupon
    {
        Accept(services.GetRequiredService<IRepository<Coupon, CouponId>>().Save(coupon));
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Without_a_value_there_can_be_any_number()
    {
        var (coupon, customer) = (CouponId.New(), CustomerId.New());

        Assert.Null(await TryAsync(s => HoldAsync(s, null, null)));
        Assert.Null(await TryAsync(s => HoldAsync(s, customer)));
        Assert.Equal("redemption_exists", await TryAsync(s => HoldAsync(s, customer)));

        Task HoldAsync(IServiceProvider services, params CustomerId?[] customers)
        {
            foreach (var one in customers) Accept(services.GetRequiredService<IRepository<Redemption, RedemptionId>>().Save(Redemption.Hold(coupon, OrderId.New(), one)));
            return Task.CompletedTask;
        }
    }
}

public sealed class SqliteUniqueTests(SqliteVenue venue) : UniqueTests(venue), IClassFixture<SqliteVenue>;

public sealed class PostgresUniqueTests(PostgresVenue venue) : UniqueTests(venue), IClassFixture<PostgresVenue>;
