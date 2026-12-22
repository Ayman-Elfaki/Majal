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
        var ids = tabs.Select(tab => s.GetRequiredService<IRepository<Tab, TabId>>().Save(tab).IsAccepted(out var saved, out _) ? saved.Id : throw new InvalidOperationException()).ToList();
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

    private Task<T> WithTabsAsync<T>(Func<IRepository<Tab, TabId, TabRow>, Task<T>> work) => venue.AsSystem(s => work(s.GetRequiredService<IRepository<Tab, TabId, TabRow>>()));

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

        Assert.Equal((1, 2), (first.Rounds, second.Rounds));
        Assert.Equal(first.Id, second.Id);

        async Task<TabView> RoundAsync()
        {
            var response = await _manager.PostAsJsonAsync("/tabs", Of("Ann"), Ct);
            // It may have been there already, so it is never announced as new.
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<TabView>(Ct))!;
        }
    }

    [Fact]
    public async Task Several_in_the_state_are_a_mistake()
    {
        await GivenAsync(Open("Ann"), Open("Ann"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => WithTabsAsync(tabs => tabs.FindAsync(new TabOf(_branch, GuestName.Create("Ann")), Ct)));

        Assert.Equal("The specification has to mean one tab, but several match.", error.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _manager.PostAsJsonAsync("/tabs/rounds", Of("Ann"), Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _manager.PostAsJsonAsync("/tabs", Of("Ann"), Ct));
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
    public async Task A_list_has_the_oldest_in_the_state_up_to_its_limit()
    {
        var ids = await InTurnAsync("A", "B", "C", "D");
        await GivenAsync(Accept(Open("E")).Settle());
        await GivenAsync(Accept(Open("F")).Void());

        Assert.Equal([ids[1], ids[2]], await _manager.GetFromJsonAsync<List<TabId>>($"/tabs/{ids[0]}/others?branch={_branch}", Ct));
        Assert.Empty((await _manager.GetFromJsonAsync<List<TabId>>($"/tabs/{ids[0]}/others?branch={BranchId.New()}", Ct))!);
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
    public async Task A_job_changes_all_it_loaded()
    {
        var ids = await InTurnAsync("A", "B", "C");

        Assert.Equal(HttpStatusCode.NoContent, (await _manager.PostAsJsonAsync("/tabs/settle", new { branch = _branch }, Ct)).StatusCode);

        for (var i = 0; await FindAsync(ids[1]) is Tab.Open; i++)
        {
            Assert.True(i < 100, "The job did not run.");
            await Task.Delay(100, Ct);
        }

        Assert.IsType<Tab.Settled>(await FindAsync(ids[0]));
        Assert.IsType<Tab.Open>(await FindAsync(ids[2]));
    }

    [Fact]
    public async Task A_reaction_loads_by_what_its_event_says()
    {
        var ids = await GivenAsync(Open("A"), Open("B"));

        foreach (var id in ids) Assert.Equal(HttpStatusCode.NoContent, (await _manager.PostAsync($"/tabs/{id}/void", null, Ct)).StatusCode);

        Assert.Equal([2], await venue.AsSystem(s => s.GetRequiredService<IQueryable<TallyRow>>().Where(new TallyOf(_branch)).Select(row => row.Voided).ToListAsync(Ct)));
    }

    [Fact]
    public async Task A_repository_and_a_query_find_hidden_ones_only_on_purpose()
    {
        await GivenAsync(Open("A"));
        await GivenAsync(Accept(Open("B")).Void());
        var (gone, all) = (new TabOf(_branch, GuestName.Create("B")), new TabsAt(_branch));

        await venue.AsSystem(async s =>
        {
            var tabs = s.GetRequiredService<IRepository<Tab, TabId, TabRow>>();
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
    public async Task What_is_found_is_as_this_unit_of_work_last_saved_it()
    {
        await GivenAsync(Open("Ann"));

        var (found, rows) = await WithTabsAsync(async tabs =>
        {
            var ann = new TabOf(_branch, GuestName.Create("Ann"));
            _ = tabs.Save(((Tab.Open)(await tabs.FindAsync(ann, Ct))!).AddRound());
            _ = tabs.Save(Open("New"));
            return ((await tabs.FindAsync(ann, Ct))!.Rounds, (await tabs.ListAsync(new TabsAt(_branch), 10, Ct)).Count);
        });

        // The change is there, but what is not committed yet is not found.
        Assert.Equal((2, 1), (found, rows));
    }
}

public sealed class SqliteSpecificationTests(SqliteVenue venue) : SpecificationTests(venue), IClassFixture<SqliteVenue>;

public sealed class PostgresSpecificationTests(PostgresVenue venue) : SpecificationTests(venue), IClassFixture<PostgresVenue>;
