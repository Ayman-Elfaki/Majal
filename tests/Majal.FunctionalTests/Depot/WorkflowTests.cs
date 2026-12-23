using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Wolverine.Persistence.Durability;

namespace Majal.FunctionalTests.Depot;

/// <summary>What workflows promise, whatever runs their timeouts.</summary>
public abstract class WorkflowTests(DepotServer server)
{
    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected DepotServer Server => server;

    protected Task<DepotApp> StartAsync() => server.StartAsync(server.NewDatabase());

    protected static async Task<(HttpStatusCode Status, string Body)> PostAsync(DepotApp app, string route, object? body = null)
    {
        var answer = await app.Client.PostAsJsonAsync(route, body ?? new { }, Ct);
        return (answer.StatusCode, await answer.Content.ReadAsStringAsync(Ct));
    }

    protected static async Task<Guid> BookAsync(DepotApp app, string plan)
    {
        var shipment = Guid.NewGuid();
        var (status, body) = await PostAsync(app, "/shipments", new { shipment, plan });
        Assert.True(status == HttpStatusCode.Created, body);
        return shipment;
    }

    [Fact]
    public async Task It_starts_with_what_it_is_about()
    {
        await using var app = await StartAsync();

        // No waiting: it is there as soon as the request is answered.
        Assert.Equal("moving", await app.TrackingAsync(await BookAsync(app, "slow")));

        var refused = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await PostAsync(app, "/shipments", new { shipment = refused, plan = "slow", refuse = true })).Status);
        Assert.Null(await app.TrackingAsync(refused));
    }

    [Fact]
    public async Task Timeouts_move_it_on_until_the_end()
    {
        await using var app = await StartAsync();

        var shipment = await BookAsync(app, "quick");
        await app.UntilTrackedAsync(shipment, "lost");
        await app.UntilNotedAsync("reminder 2");
        await Task.Delay(1500, Ct);

        // Each once: two by moments, two by an interval that starts over.
        Assert.Equal(["check 1", "check 2", "reminder 1", "reminder 2"], (await app.NotesAsync()).Where(n => n != "tick").Order());
        Assert.Equal((1, 1), (app.Trouble.Runs("check 2"), app.Trouble.Runs("reminder 2")));
    }

    [Fact]
    public async Task An_event_ends_the_waiting()
    {
        await using var app = await StartAsync();

        var shipment = await BookAsync(app, "quick");
        await PostAsync(app, $"/shipments/{shipment}/arrive");
        await app.UntilTrackedAsync(shipment, "arrived");
        var notes = (await app.NotesAsync()).Count(n => n != "tick");
        await Task.Delay(2500, Ct);

        Assert.Equal("arrived", await app.TrackingAsync(shipment));
        Assert.Equal(notes, (await app.NotesAsync()).Count(n => n != "tick"));
    }

    [Fact]
    public async Task A_late_event_still_counts()
    {
        await using var app = await StartAsync();
        var shipment = await BookAsync(app, "quick");
        await app.UntilTrackedAsync(shipment, "lost");

        await PostAsync(app, $"/shipments/{shipment}/arrive");

        await app.UntilNotedAsync("turned up");
        Assert.Equal("arrived", await app.TrackingAsync(shipment));
    }

    [Fact]
    public async Task An_event_in_the_commit_changes_both_or_nothing()
    {
        await using var app = await StartAsync();
        var shipment = await BookAsync(app, "slow");

        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(app, $"/shipments/{shipment}/call-off")).Status);
        Assert.Equal("stopped", await app.TrackingAsync(shipment));

        // Both change the workflow, so the second must not win with what it read before the first.
        var raced = await BookAsync(app, "slow");
        app.Trouble.OnRun = async (name, _) =>
        {
            if (name != "call off") return;
            app.Trouble.OnRun = (_, _) => Task.CompletedTask;
            await PostAsync(app, $"/shipments/{raced}/arrive");
            await app.UntilTrackedAsync(raced, "arrived");
        };
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(app, $"/shipments/{raced}/call-off")).Status);
        Assert.Equal("arrived", await app.TrackingAsync(raced));
    }

    [Fact]
    public async Task Without_a_workflow_events_go_on_as_before()
    {
        await using var app = await StartAsync();
        var shipment = await BookAsync(app, "untracked");

        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(app, $"/shipments/{shipment}/call-off")).Status);

        Assert.Null(await app.TrackingAsync(shipment));
    }

    [Fact]
    public async Task It_starts_once()
    {
        await using var app = await StartAsync();
        var shipment = await BookAsync(app, "slow");
        var (status, body) = await PostAsync(app, $"/shipments/{shipment}/again");
        Assert.Equal((HttpStatusCode.Conflict, true), (status, body.Contains("tracking_exists")));

        // Started by a feature, nobody looks first, so the database has to say it.
        var payment = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(app, "/online-payments", new { payment, minutes = 20 })).Status);
        (status, body) = await PostAsync(app, "/online-payments", new { payment, minutes = 20 });
        Assert.Equal((HttpStatusCode.Conflict, true), (status, body.Contains("online_payment_exists")));

        var racing = Guid.NewGuid();
        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => PostAsync(app, "/online-payments", new { payment = racing, minutes = 20 })));
        Assert.Equal((1, 7), (answers.Count(a => a.Status == HttpStatusCode.Created), answers.Count(a => a.Status == HttpStatusCode.Conflict)));
    }

    [Fact]
    public async Task A_timeout_and_an_event_at_once_do_not_both_win()
    {
        await using var app = await StartAsync();
        var shipments = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => BookAsync(app, "quick")));

        await Task.WhenAll(shipments.Select(async (shipment, i) =>
        {
            await Task.Delay(i * 75, Ct);
            // Refused only by a race that it lost, and then the client tries again.
            while ((await PostAsync(app, $"/shipments/{shipment}/call-off")).Status != HttpStatusCode.NoContent) await Task.Delay(20, Ct);
        }));
        var states = await Task.WhenAll(shipments.Select(app.TrackingAsync));
        await Task.Delay(1500, Ct);

        // Whoever was lost before stays lost; nobody stopped goes on.
        Assert.All(states, state => Assert.Contains(state, (string[])["stopped", "lost"]));
        Assert.Equal(states, await Task.WhenAll(shipments.Select(app.TrackingAsync)));
    }
}

/// <summary>What only stored timers can promise.</summary>
public abstract class DurableWorkflowTests(DepotServer server) : WorkflowTests(server)
{
    [Fact]
    public async Task A_restart_forgets_no_timeout()
    {
        var database = Server.NewDatabase();
        Guid shipment;
        await using (var first = await Server.StartAsync(database))
        {
            first.Trouble.ForgetsToPublish = true;
            shipment = await BookAsync(first, "quick");
        }

        await using var second = await Server.StartAsync(database);
        await second.UntilTrackedAsync(shipment, "lost");
        Assert.Equal(1, second.Trouble.Runs("check 1"));
    }

    [Fact]
    public async Task A_timeout_that_is_refused_is_not_forgotten()
    {
        await using var app = await StartAsync();
        var shipment = await BookAsync(app, "hopeless");

        var store = app.Services.GetRequiredService<IMessageStore>();
        await app.UntilAsync(async () => (await store.Admin.FetchCountsAsync()).DeadLetter == 1, "the dead letter");

        Assert.Equal("overdue", await app.TrackingAsync(shipment));
    }
}

/// <summary>The payment of a real system, on a clock that the tests turn.</summary>
public sealed class OnlinePaymentTests(InMemoryServer server) : IClassFixture<InMemoryServer>
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2027, 1, 4, 9, 0, 0, TimeSpan.Zero));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(DepotApp App, Guid Payment)> BeginAsync(int minutes)
    {
        var app = await server.StartAsync(server.NewDatabase(), clock: _clock);
        var payment = Guid.NewGuid();
        (await app.Client.PostAsJsonAsync("/online-payments", new { payment, minutes }, Ct)).EnsureSuccessStatusCode();
        return (app, payment);
    }

    private async Task<string> AfterAsync(DepotApp app, Guid payment, double minutes)
    {
        _clock.Advance(TimeSpan.FromMinutes(minutes));
        await app.Services.RunDueWorkAsync();
        var answer = await app.Client.GetFromJsonAsync<JsonElement>($"/online-payments/{payment}", Ct);
        return $"{answer.GetProperty("state").GetString()} {app.Trouble.Runs("ask gateway")}";
    }

    [Fact]
    public async Task Nobody_pays()
    {
        var (app, payment) = await BeginAsync(minutes: 30);
        await using var _ = app;

        Assert.Equal("waiting 0", await AfterAsync(app, payment, 1.9));
        Assert.Equal("waiting 1", await AfterAsync(app, payment, 0.1));
        Assert.Equal("waiting 2", await AfterAsync(app, payment, 10));
        // A check after 42 minutes would come too late, so it looks once more five minutes after the end.
        Assert.Equal("waiting 2", await AfterAsync(app, payment, 22.9));
        Assert.Equal("expired 3", await AfterAsync(app, payment, 0.1));
        Assert.Equal("expired 3", await AfterAsync(app, payment, 7 * 24 * 60 - 0.1));
        Assert.Equal("closed 3", await AfterAsync(app, payment, 0.1));
    }

    [Fact]
    public async Task The_message_never_came()
    {
        var (app, payment) = await BeginAsync(minutes: 30);
        await using var _ = app;
        app.Trouble.Gateway = GatewayAnswer.Paid;

        Assert.Equal("paid 1", await AfterAsync(app, payment, 2));
        Assert.Equal("paid 1", await AfterAsync(app, payment, 60 * 24 * 30));
    }

    [Fact]
    public async Task The_gateway_does_not_answer_the_last_look()
    {
        var (app, payment) = await BeginAsync(minutes: 5);
        await using var _ = app;
        app.Trouble.Gateway = null;

        await AfterAsync(app, payment, 2);
        Assert.Equal("last_look 2", await AfterAsync(app, payment, 8));
        Assert.Equal("last_look 2", await AfterAsync(app, payment, 9.9));
        Assert.Equal("expired 2", await AfterAsync(app, payment, 0.1));
    }

    [Theory]
    [InlineData(6 * 24 * 60, HttpStatusCode.NoContent, "given_back 1")]
    [InlineData(8 * 24 * 60, HttpStatusCode.UnprocessableEntity, "closed 1")]
    public async Task Money_comes_late(double minutesLater, HttpStatusCode status, string outcome)
    {
        var (app, payment) = await BeginAsync(minutes: 1);
        await using var _ = app;
        Assert.Equal("expired 1", await AfterAsync(app, payment, 6));

        await AfterAsync(app, payment, minutesLater);
        Assert.Equal(status, (await app.Client.PostAsync($"/online-payments/{payment}/paid", null, Ct)).StatusCode);

        Assert.Equal(outcome, await AfterAsync(app, payment, 0));
    }

    [Fact]
    public async Task The_deadline_can_be_read()
    {
        var (app, payment) = await BeginAsync(minutes: 30);
        await using var _ = app;

        var answer = await app.Client.GetFromJsonAsync<JsonElement>($"/online-payments/{payment}", Ct);

        Assert.Equal(_clock.GetUtcNow().AddMinutes(2), answer.GetProperty("deadline").GetDateTimeOffset());
    }
}

/// <summary>Timeouts on a turned clock, in the cases where one could get lost or come twice.</summary>
public sealed class DeadlineTests(InMemoryServer server) : IClassFixture<InMemoryServer>, IAsyncLifetime
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2027, 1, 4, 9, 0, 0, TimeSpan.Zero));
    private readonly Guid _relay = Guid.NewGuid();
    private DepotApp _app = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _app = await server.StartAsync(server.NewDatabase(), clock: _clock);

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    /// <param name="minutes">Its limit, with more digits than a database keeps.</param>
    private DateTimeOffset? In(double? minutes) => minutes is { } value ? _clock.GetUtcNow().AddMinutes(value).AddTicks(1234567) : null;

    private async Task BeginAsync(string plan, double? minutes) =>
        (await _app.Client.PostAsJsonAsync("/relays", new { id = _relay, plan, until = In(minutes) }, Ct)).EnsureSuccessStatusCode();

    private async Task LimitAsync(double? minutes) =>
        (await _app.Client.PostAsJsonAsync($"/relays/{_relay}/limit", new { until = In(minutes) }, Ct)).EnsureSuccessStatusCode();

    private async Task<string> AfterAsync(double minutes)
    {
        _clock.Advance(TimeSpan.FromMinutes(minutes));
        await _app.Services.RunDueWorkAsync();
        return (await _app.Client.GetFromJsonAsync<JsonElement>($"/relays/{_relay}", Ct)).GetProperty("state").GetString()!;
    }

    private async Task<long> VersionAsync() => (await _app.Client.GetFromJsonAsync<JsonElement>($"/relays/{_relay}", Ct)).GetProperty("version").GetInt64();

    [Theory]
    [InlineData("fine")]
    [InlineData("detour")]
    public async Task Two_states_can_share_a_moment(string plan)
    {
        await BeginAsync(plan, 10);

        Assert.Equal("first", await AfterAsync(10));
        Assert.Equal("third", await AfterAsync(0.01));
        Assert.Equal(1, _app.Trouble.Runs("finish"));
    }

    [Fact]
    public async Task A_moment_can_be_moved_and_removed()
    {
        await BeginAsync("fine", null);
        Assert.Equal("first", await AfterAsync(10_000));

        await LimitAsync(10);
        await LimitAsync(20);
        Assert.Equal("first", await AfterAsync(11));
        await LimitAsync(null);
        Assert.Equal("first", await AfterAsync(11));
        await LimitAsync(5);

        Assert.Equal("third", await AfterAsync(5.1));
        Assert.Equal(1, _app.Trouble.Runs("finish"));
    }

    [Fact]
    public async Task Two_timers_for_one_moment_finish_once()
    {
        await BeginAsync("fine", null);
        // Setting the same moment again adds a timer, as the first cannot be called off.
        var again = In(5);
        foreach (var until in new[] { again, null, again })
            (await _app.Client.PostAsJsonAsync($"/relays/{_relay}/limit", new { until }, Ct)).EnsureSuccessStatusCode();
        // Neither commits before the other has come as far.
        using var both = new Barrier(2);
        _app.Trouble.OnRun = (_, _) =>
        {
            both.SignalAndWait(TimeSpan.FromSeconds(5), Ct);
            return Task.CompletedTask;
        };

        Assert.Equal("third", await AfterAsync(5.1));

        Assert.Equal(2, _app.Trouble.Runs("finish"));
        // The start, three limits and two steps: whoever came second has left no trace.
        Assert.Equal(6, await VersionAsync());
    }

    [Theory]
    [InlineData("stays", "first", 0, 1)]
    [InlineData("circle", "first", 0, 1)]
    [InlineData("disputed", "second", 3, 2)]
    public async Task A_timeout_that_changes_nothing_counts_as_failed(string plan, string state, int finishes, long version)
    {
        await BeginAsync(plan, 10);

        // At once, and after each of the two delays.
        for (var i = 0; i < 6; i++) Assert.Equal(i == 0 ? "first" : state, await AfterAsync(i == 0 ? 10 : 0.05));

        Assert.Equal(finishes, _app.Trouble.Runs("finish"));
        // Nothing was stored, or it would look as if the timeout had done its work.
        Assert.Equal(version, await VersionAsync());
    }
}

public sealed class InMemoryWorkflowTests(InMemoryServer server) : WorkflowTests(server), IClassFixture<InMemoryServer>;

public sealed class SqliteWorkflowTests(WolverineSqliteServer server) : DurableWorkflowTests(server), IClassFixture<WolverineSqliteServer>;

public sealed class PostgresWorkflowTests(WolverinePostgresServer server) : DurableWorkflowTests(server), IClassFixture<WolverinePostgresServer>
{
    [Fact]
    public async Task Two_instances_share_the_timeouts()
    {
        var database = Server.NewDatabase();
        await using var first = await Server.StartAsync(database, PostgresBackgroundTests.Quick);
        await using var second = await Server.StartAsync(database, PostgresBackgroundTests.Quick);

        var shipments = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => BookAsync(i % 2 == 0 ? first : second, "quick")));
        foreach (var shipment in shipments) await first.UntilTrackedAsync(shipment, "lost");
        await Task.Delay(1500, Ct);

        var notes = (await first.NotesAsync()).CountBy(n => n).ToDictionary();
        Assert.All(["check 1", "check 2", "reminder 1", "reminder 2"], note => Assert.Equal(20, notes[note]));
    }
}
