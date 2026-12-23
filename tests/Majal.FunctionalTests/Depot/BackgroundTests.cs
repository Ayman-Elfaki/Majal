using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using Wolverine.Persistence.Durability;

namespace Majal.FunctionalTests.Depot;

/// <summary>What background work promises, whatever runs it.</summary>
public abstract class BackgroundTests(DepotServer server)
{
    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected DepotServer Server => server;

    protected Task<DepotApp> StartAsync() => server.StartAsync(server.NewDatabase());

    protected static Task<HttpResponseMessage> PackAsync(DepotApp app, string label, bool refuse = false) => app.Client.PostAsJsonAsync("/parcels", new { label, refuse }, Ct);

    /// <summary>Sends something harmless and waits for it, so that whatever went out before it had its chance.</summary>
    protected static async Task SettleAsync(DepotApp app)
    {
        var last = Guid.NewGuid().ToString();
        (await app.Client.PostAsJsonAsync("/reminders", new { text = last, milliseconds = 700 }, Ct)).EnsureSuccessStatusCode();
        await app.UntilNotedAsync(last);
    }

    [Fact]
    public async Task Every_subscriber_gets_the_whole_event()
    {
        await using var app = await StartAsync();

        Assert.Equal(HttpStatusCode.Created, (await PackAsync(app, "a")).StatusCode);

        await app.UntilNotedAsync("listed a: 2 pen, 1 ink");
        await app.UntilNotedAsync("asked a");
        await app.UntilAsync(() => IsSentAsync(app), "the parcel to be sent");
    }

    [Fact]
    public async Task A_refused_request_sends_nothing()
    {
        await using var app = await StartAsync();

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await PackAsync(app, "a", refuse: true)).StatusCode);
        await SettleAsync(app);

        Assert.Equal(0, app.Trouble.Runs("asked a") + app.Trouble.Runs("list a"));
    }

    [Fact]
    public async Task A_request_that_loses_a_race_sends_nothing()
    {
        await using var app = await StartAsync();
        var id = await PackUnsentAsync(app);
        app.Trouble.OnRun = async (name, _) =>
        {
            if (name == "relabel loser") (await app.Client.PostAsJsonAsync($"/parcels/{id}/label", new { label = "winner" }, Ct)).EnsureSuccessStatusCode();
        };

        Assert.Equal(HttpStatusCode.Conflict, (await app.Client.PostAsJsonAsync($"/parcels/{id}/label", new { label = "loser" }, Ct)).StatusCode);
        await app.UntilNotedAsync("relabeled winner");
        await SettleAsync(app);

        Assert.Equal(0, app.Trouble.Runs("relabeled loser"));
    }

    [Fact]
    public async Task One_subscriber_that_fails_is_tried_again_alone()
    {
        await using var app = await StartAsync();
        app.Trouble.OnRun = (name, _) => name == "send a" && app.Trouble.Runs(name) < 3 ? throw new InvalidOperationException("Not yet.") : Task.CompletedTask;

        await PackAsync(app, "a");
        await app.UntilAsync(() => IsSentAsync(app), "the parcel to be sent");
        await SettleAsync(app);

        Assert.Equal(3, app.Trouble.Runs("send a"));
        Assert.Single(await app.NotesAsync(), n => n.StartsWith("listed a", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_refusal_is_not_tried_again()
    {
        await using var app = await StartAsync();

        (await app.Client.PostAsJsonAsync("/reminders", new { text = "refuse this", milliseconds = 0 }, Ct)).EnsureSuccessStatusCode();
        await SettleAsync(app);

        Assert.Equal(1, app.Trouble.Runs("refuse this"));
        Assert.DoesNotContain("refuse this", await app.NotesAsync());
    }

    private static async Task<int[]> StampsAsync(DepotApp app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IQueryable<StampRow>>().Select(s => s.Count).ToArrayAsync(Ct);
    }

    private static async Task StampAsync(DepotApp app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        _ = scope.ServiceProvider.GetRequiredService<IRepository<Stamp, StampId>>().Save(Stamp.First(Label.Create("a")));
        Assert.Null(await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(Ct));
    }

    [Fact]
    public async Task A_job_that_starts_what_somebody_else_just_started_goes_on_with_it()
    {
        await using var app = await StartAsync();
        app.Trouble.OnRun = (name, _) => name == "stamp a" && app.Trouble.Runs(name) == 1 ? StampAsync(app) : Task.CompletedTask;

        (await app.Client.PostAsJsonAsync("/stamps", new { label = "a", looks = true }, Ct)).EnsureSuccessStatusCode();
        await app.UntilAsync(async () => await StampsAsync(app) is [2], "the stamp to be used twice");

        Assert.Equal(2, app.Trouble.Runs("stamp a"));
    }

    [Fact]
    public async Task A_job_that_never_looks_is_refused_in_the_end()
    {
        await using var app = await StartAsync();
        await StampAsync(app);

        (await app.Client.PostAsJsonAsync("/stamps", new { label = "a", looks = false }, Ct)).EnsureSuccessStatusCode();
        await app.UntilAsync(() => Task.FromResult(app.Trouble.Runs("stamp a") == 4), "the job to give up");
        await SettleAsync(app);

        Assert.Equal(4, app.Trouble.Runs("stamp a"));
        Assert.Equal(1, Assert.Single(await StampsAsync(app)));
    }

    [Fact]
    public async Task A_subscriber_that_loses_a_race_runs_again()
    {
        await using var app = await StartAsync();
        app.Trouble.OnRun = async (name, services) =>
        {
            if (name != "send a" || app.Trouble.Runs(name) > 1) return;
            await using var scope = services.GetRequiredService<IServiceScopeFactory>().CreateAsyncScope();
            scope.ServiceProvider.ActAsSystem();
            var parcels = scope.ServiceProvider.GetRequiredService<IRepository<Parcel, ParcelId>>();
            var id = await scope.ServiceProvider.GetRequiredService<IQueryable<ParcelRow>>().Select(p => p.Id).SingleAsync(Ct);
            _ = parcels.Save(((Parcel.Packed)(await parcels.FindAsync(id, Ct))!).Relabel(Label.Create("changed")));
            Assert.Null(await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(Ct));
        };

        await PackAsync(app, "a");
        await app.UntilAsync(() => IsSentAsync(app), "the parcel to be sent");

        Assert.Equal(2, app.Trouble.Runs("send a"));
        // What the first run asked for went away with it.
        await AssertFollowUpsAsync(app, "changed");
    }

    [Fact]
    public async Task Background_work_asks_for_more_work()
    {
        await using var app = await StartAsync();

        await PackAsync(app, "a");

        await AssertFollowUpsAsync(app);
        Assert.Equal(1, app.Trouble.Runs("send a"));
    }

    private static async Task AssertFollowUpsAsync(DepotApp app, string label = "a")
    {
        var sent = $"sent {label}";
        await app.UntilNotedAsync("asked by sending a");
        await app.UntilNotedAsync(sent);
        await SettleAsync(app);
        Assert.Equal((1, 1), (app.Trouble.Runs("asked by sending a"), app.Trouble.Runs("note sent")));
        var notes = await app.NotesAsync();
        Assert.Single(notes, "asked by sending a");
        Assert.Single(notes, sent);
    }

    [Fact]
    public async Task A_failure_after_the_commit_neither_holds_work_back_nor_repeats_it()
    {
        await using var app = await StartAsync();
        app.Trouble.FailsAfter = "PackParcel";
        await Assert.ThrowsAsync<InvalidOperationException>(() => PackAsync(app, "a"));
        await app.UntilNotedAsync("asked a");

        app.Trouble.FailsAfter = "WriteNote";
        (await app.Client.PostAsJsonAsync("/reminders", new { text = "once", milliseconds = 0 }, Ct)).EnsureSuccessStatusCode();
        await app.UntilNotedAsync("once");
        app.Trouble.FailsAfter = null;
        await SettleAsync(app);

        Assert.Single(await app.NotesAsync(), "once");
    }

    [Fact]
    public async Task A_job_waits_for_its_time()
    {
        await using var app = await StartAsync();
        var start = DateTimeOffset.UtcNow;

        (await app.Client.PostAsJsonAsync("/reminders", new { text = "later", milliseconds = 1500 }, Ct)).EnsureSuccessStatusCode();
        await app.UntilNotedAsync("later");

        Assert.True(DateTimeOffset.UtcNow - start >= TimeSpan.FromSeconds(1.5));
    }

    [Fact]
    public async Task A_schedule_runs_by_itself()
    {
        await using var app = await StartAsync();

        await app.UntilAsync(async () => (await app.NotesAsync()).Count(n => n == "tick") >= 2, "two ticks");
    }

    protected static async Task<bool> IsSentAsync(DepotApp app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IQueryable<ParcelRow>>().InState<Parcel.Sent>().AnyAsync(Ct);
    }

    /// <summary>A parcel that the subscriber gives up on, so it stays packed.</summary>
    private static async Task<Guid> PackUnsentAsync(DepotApp app)
    {
        app.Trouble.OnRun = (name, _) => name == "send kept" ? throw new InvalidOperationException("Never.") : Task.CompletedTask;
        var answer = await (await PackAsync(app, "kept")).Content.ReadFromJsonAsync<JsonElement>(Ct);
        await app.UntilAsync(() => Task.FromResult(app.Trouble.Runs("send kept") == 3), "the subscriber to give up");
        return answer.GetProperty("id").GetGuid();
    }
}

/// <summary>What only stored work can promise.</summary>
public abstract class DurableTests(DepotServer server) : BackgroundTests(server)
{
    [Fact]
    public async Task A_crash_between_commit_and_publishing_loses_nothing()
    {
        var database = Server.NewDatabase();
        await using (var first = await Server.StartAsync(database))
        {
            first.Trouble.ForgetsToPublish = true;
            Assert.Equal(HttpStatusCode.Created, (await PackAsync(first, "a")).StatusCode);
            await Task.Delay(1000, Ct);
            Assert.Equal(0, first.Trouble.Runs("asked a"));
        }

        await using var second = await Server.StartAsync(database);
        await second.UntilNotedAsync("asked a");
        await second.UntilNotedAsync("listed a: 2 pen, 1 ink");
    }

    [Fact]
    public async Task Work_that_cannot_be_started_is_found_again_while_the_application_runs()
    {
        await using var app = await StartAsync();
        WolverineOutbox.BeforeFlush.Value = () => throw new InvalidOperationException("The queue is closed.");
        await PackAsync(app, "a");
        WolverineOutbox.BeforeFlush.Value = null;

        await app.UntilNotedAsync("asked a");
        await app.UntilNotedAsync("listed a: 2 pen, 1 ink");
        Assert.Equal(1, app.Trouble.Runs("asked a"));
    }

    [Fact]
    public async Task What_is_given_up_goes_to_the_dead_letters()
    {
        await using var app = await StartAsync();
        app.Trouble.OnRun = (name, _) => name == "send a" ? throw new InvalidOperationException("Never.") : Task.CompletedTask;

        await PackAsync(app, "a");
        var store = app.Services.GetRequiredService<IMessageStore>();
        await app.UntilAsync(async () => (await store.Admin.FetchCountsAsync()).DeadLetter == 1, "the dead letter");

        Assert.Equal(3, app.Trouble.Runs("send a"));
    }

    [Fact]
    public async Task The_same_occurrence_is_stored_once()
    {
        await using var app = await StartAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
        for (var i = 0; i < 2; i++)
        {
            await bus.PublishAsync(new FeatureMessage<WriteNote.Slice>("""{"Text":"twice"}"""), new DeliveryOptions { DeduplicationId = "one" });
        }

        await app.UntilAsync(() => Task.FromResult(app.Trouble.Runs("twice") >= 2), "both messages");
        await SettleAsync(app);

        Assert.Equal(2, app.Trouble.Runs("twice"));
        Assert.Single(await app.NotesAsync(), "twice");
    }
}

public sealed class InMemoryBackgroundTests(InMemoryServer server) : BackgroundTests(server), IClassFixture<InMemoryServer>;

public sealed class SqliteBackgroundTests(WolverineSqliteServer server) : DurableTests(server), IClassFixture<WolverineSqliteServer>;

public sealed class PostgresBackgroundTests(WolverinePostgresServer server) : DurableTests(server), IClassFixture<WolverinePostgresServer>
{
    [Fact]
    public async Task Two_instances_share_one_schedule()
    {
        var database = Server.NewDatabase();
        await using var first = await Server.StartAsync(database, Quick);
        await using var second = await Server.StartAsync(database, Quick);

        await first.UntilAsync(async () => (await first.NotesAsync()).Contains("tick"), "the first tick", 90);
        var start = DateTimeOffset.UtcNow;
        var before = (await first.NotesAsync()).Length;
        await Task.Delay(TimeSpan.FromSeconds(10), Ct);
        var ticks = (await first.NotesAsync()).Length - before;
        var seconds = (DateTimeOffset.UtcNow - start).TotalSeconds;

        // Twice as many would mean that both run it.
        Assert.InRange(ticks, seconds / 2 - 2, seconds / 2 + 2);
    }

    /// <summary>Several instances agree as in production, only sooner.</summary>
    internal static void Quick(WolverineOptions options)
    {
        options.Durability.Mode = DurabilityMode.Balanced;
        options.Durability.FirstHealthCheckExecution = TimeSpan.Zero;
        options.Durability.HealthCheckPollingTime = TimeSpan.FromSeconds(1);
        options.Durability.CheckAssignmentPeriod = TimeSpan.FromSeconds(1);
    }
}
