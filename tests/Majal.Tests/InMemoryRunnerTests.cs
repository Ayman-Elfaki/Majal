using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;

namespace Majal.Tests;

/// <summary>Background work in memory, on a clock that the tests turn.</summary>
public sealed class InMemoryRunnerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Happened(string Name) : IDomainEvent;

    private sealed record Work(string Name) : IJob;

    private sealed record Tick : IJob;

    private sealed class Log
    {
        private readonly List<string> _entries = [];

        public Func<string, SliceContext, Task<SliceResult>> Handle { get; set; } = (_, _) => Done;

        public string[] Entries
        {
            get { lock (_entries) return [.. _entries]; }
        }

        public void Add(string entry)
        {
            lock (_entries) _entries.Add(entry);
        }
    }

    private static Task<SliceResult> Done => Task.FromResult<SliceResult>(new Completed(null));

    private static Task<SliceResult> RunAsync(string name, SliceContext context)
    {
        var log = context.Service<Log>();
        log.Add(name);
        return log.Handle(name, context);
    }

    private sealed class DoWork : JobSlice<Work>
    {
        public override string Name => "DoWork";

        protected override Task<SliceResult> HandleAsync(Work input, SliceContext context, CancellationToken cancellationToken) => InMemoryRunnerTests.RunAsync(input.Name, context);
    }

    private sealed class Hourly : JobSlice<Tick>
    {
        public override string Name => "Hourly";

        public override JobSchedule Schedule => new("0 * * * *", null, new Tick());

        protected override Task<SliceResult> HandleAsync(Tick input, SliceContext context, CancellationToken cancellationToken) => InMemoryRunnerTests.RunAsync("tick", context);
    }

    private sealed class First : SubscriberSlice<Happened>
    {
        public override string Name => "First";

        protected override Task<SliceResult> HandleAsync(Happened input, SliceContext context, CancellationToken cancellationToken) => InMemoryRunnerTests.RunAsync("first " + input.Name, context);
    }

    private sealed class Second : SubscriberSlice<Happened>
    {
        public override string Name => "Second";

        protected override Task<SliceResult> HandleAsync(Happened input, SliceContext context, CancellationToken cancellationToken) => InMemoryRunnerTests.RunAsync("second " + input.Name, context);
    }

    private sealed class WorkModule : IModule
    {
        public static string Name => "work";

        public static void Describe(IModuleVisitor visitor)
        {
            visitor.Job<DoWork, Work>();
            visitor.Job<Hourly, Tick>();
            visitor.Subscriber<First, Happened>();
            visitor.Subscriber<Second, Happened>();
        }
    }

    private sealed class Commit : IUnitOfWork
    {
        public static readonly AsyncLocal<Func<Refused?>?> Answer = new();

        public Task<Refused?> CommitAsync(CancellationToken cancellationToken = default) => Task.FromResult(Answer.Value?.Invoke());
    }

    private sealed class FailsAfterwards : IBehavior
    {
        public async Task<SliceResult> InvokeAsync(ISlice slice, SliceContext context, Func<Task<SliceResult>> next, CancellationToken cancellationToken)
        {
            await next();
            throw new InvalidOperationException("Too late.");
        }
    }

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 1, 1, 8, 30, 0, TimeSpan.Zero));
    private readonly Log _log = new();

    private ServiceProvider Services(Action<MajalBuilder>? configure = null) => new ServiceCollection()
        .AddSingleton<TimeProvider>(_clock).AddSingleton(_log).AddScoped<IUnitOfWork, Commit>()
        .AddMajal(m =>
        {
            m.Module<WorkModule>();
            configure?.Invoke(m);
        }).BuildServiceProvider();

    /// <summary>Runs a job by hand whose handler is <paramref name="handle"/>.</summary>
    private async Task<SliceResult> InSliceAsync(IServiceProvider services, Action<SliceContext> handle, SliceResult? answer = null)
    {
        await using var scope = services.CreateAsyncScope();
        var before = _log.Handle;
        _log.Handle = (name, context) =>
        {
            if (name != "caller") return before(name, context);
            handle(context);
            return Task.FromResult(answer ?? new Completed(null));
        };
        return await new DoWork().RunAsync(new Work("caller"), new SliceContext(scope.ServiceProvider, new ClaimsPrincipal()), Ct);
    }

    private static IJobs Jobs(SliceContext context) => context.Service<IJobs>();

    [Fact]
    public async Task Every_subscriber_hears_of_an_event_after_the_commit()
    {
        await using var services = Services();

        await InSliceAsync(services, context => context.Service<DomainEvents>().Add(new Happened("x")));
        Assert.Equal(["caller"], _log.Entries);
        await services.RunDueWorkAsync();

        Assert.Equal(["caller", "first x", "second x"], _log.Entries.Order());
    }

    [Fact]
    public async Task A_refused_slice_hands_nothing_over()
    {
        await using var services = Services();

        await InSliceAsync(services, context => Jobs(context).Enqueue(new Work("x")), new Refused("no", "No."));
        await services.RunDueWorkAsync();

        Assert.Equal(["caller"], _log.Entries);
    }

    [Fact]
    public async Task A_slice_that_loses_the_race_hands_nothing_over()
    {
        await using var services = Services();
        Commit.Answer.Value = () => new Refused("concurrency", "Changed.", RefusalKind.Conflict);

        await InSliceAsync(services, context => Jobs(context).Enqueue(new Work("x")));
        Commit.Answer.Value = null;
        await services.RunDueWorkAsync();

        Assert.Equal(["caller"], _log.Entries);
    }

    [Fact]
    public async Task Work_goes_out_even_when_a_behavior_fails_after_the_commit()
    {
        await using var services = Services(m => m.Behavior<FailsAfterwards>());

        await Assert.ThrowsAsync<InvalidOperationException>(() => InSliceAsync(services, context => Jobs(context).Enqueue(new Work("x"))));
        await services.RunDueWorkAsync();
        _clock.Advance(TimeSpan.FromMinutes(1));
        await services.RunDueWorkAsync();

        // The behavior fails for x as well, but x is stored, so it does not run again.
        Assert.Equal(["caller", "x"], _log.Entries);
    }

    [Fact]
    public async Task Work_waits_for_its_time()
    {
        await using var services = Services();
        await InSliceAsync(services, context =>
        {
            Jobs(context).Schedule(new Work("later"), TimeSpan.FromMinutes(10));
            Jobs(context).Schedule(new Work("sooner"), _clock.GetUtcNow().AddMinutes(5));
            Jobs(context).Schedule(new Work("past"), _clock.GetUtcNow().AddDays(-1));
        });

        await services.RunDueWorkAsync();
        Assert.Equal(["caller", "past"], _log.Entries);
        _clock.Advance(TimeSpan.FromMinutes(5));
        await services.RunDueWorkAsync();
        Assert.Equal(["caller", "past", "sooner"], _log.Entries);
        _clock.Advance(TimeSpan.FromMinutes(5));
        await services.RunDueWorkAsync();
        Assert.Equal(["caller", "past", "sooner", "later"], _log.Entries);
    }

    [Fact]
    public async Task Work_that_fails_runs_again_and_is_given_up_in_the_end()
    {
        await using var services = Services(m => m.RetryAfter(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(10)));
        _log.Handle = (_, _) => throw new InvalidOperationException("Broken.");
        await InSliceAsync(services, context => Jobs(context).Enqueue(new Work("x")));

        await services.RunDueWorkAsync();
        Assert.Equal(1, _log.Entries.Count(e => e == "x"));
        _clock.Advance(TimeSpan.FromSeconds(1));
        await services.RunDueWorkAsync();
        Assert.Equal(2, _log.Entries.Count(e => e == "x"));
        _clock.Advance(TimeSpan.FromSeconds(9));
        await services.RunDueWorkAsync();
        Assert.Equal(2, _log.Entries.Count(e => e == "x"));
        _clock.Advance(TimeSpan.FromSeconds(1));
        await services.RunDueWorkAsync();
        _clock.Advance(TimeSpan.FromMinutes(5));
        await services.RunDueWorkAsync();
        Assert.Equal(3, _log.Entries.Count(e => e == "x"));
    }

    [Fact]
    public async Task A_refusal_is_an_answer_and_not_a_failure()
    {
        await using var services = Services();
        _log.Handle = (_, _) => Task.FromResult<SliceResult>(new Refused("gone", "Gone.", RefusalKind.NotFound));
        await InSliceAsync(services, context => Jobs(context).Enqueue(new Work("x")));

        await services.RunDueWorkAsync();
        _clock.Advance(TimeSpan.FromMinutes(1));
        await services.RunDueWorkAsync();

        Assert.Equal(["caller", "x"], _log.Entries);
    }

    [Theory]
    [InlineData(2, 3)]
    // After four times in a row it counts as a failure, and waits like one.
    [InlineData(100, 4)]
    public async Task Work_that_loses_a_race_runs_again_at_once(int conflicts, int runs)
    {
        await using var services = Services();
        await InSliceAsync(services, context => Jobs(context).Enqueue(new Work("x")));
        Commit.Answer.Value = () => Interlocked.Decrement(ref conflicts) >= 0 ? new Refused("concurrency", "Changed.", RefusalKind.Conflict) : null;

        await services.RunDueWorkAsync();

        Assert.Equal(runs, _log.Entries.Count(e => e == "x"));
    }

    [Fact]
    public async Task Work_may_ask_for_more_work()
    {
        await using var services = Services();
        _log.Handle = (name, context) =>
        {
            if (name.Length < 4) Jobs(context).Enqueue(new Work(name + "x"));
            return Done;
        };
        await InSliceAsync(services, context => Jobs(context).Enqueue(new Work("x")));

        await services.RunDueWorkAsync();

        Assert.Equal(["caller", "x", "xx", "xxx", "xxxx"], _log.Entries);
    }

    [Fact]
    public async Task A_schedule_runs_once_for_each_occurrence_and_never_twice_at_once()
    {
        await using var services = Services();
        var release = new TaskCompletionSource();
        await services.RunDueWorkAsync();
        Assert.Empty(_log.Entries);

        _log.Handle = async (_, _) =>
        {
            await release.Task;
            return new Completed(null);
        };
        _clock.Advance(TimeSpan.FromMinutes(30));
        var first = services.RunDueWorkAsync();
        // Two more occurrences pass while the first still runs.
        _clock.Advance(TimeSpan.FromHours(2));
        var second = services.RunDueWorkAsync();
        release.SetResult();
        await Task.WhenAll(first, second);
        Assert.Equal(["tick"], _log.Entries);

        _clock.Advance(TimeSpan.FromHours(1));
        await services.RunDueWorkAsync();
        Assert.Equal(["tick", "tick"], _log.Entries);
    }

    [Fact]
    public async Task A_schedule_goes_on_after_a_failure()
    {
        await using var services = Services(m => m.RetryAfter());
        _log.Handle = (_, _) => throw new InvalidOperationException("Broken.");
        await services.RunDueWorkAsync();
        for (var i = 0; i < 3; i++)
        {
            _clock.Advance(TimeSpan.FromHours(1));
            await services.RunDueWorkAsync();
        }

        Assert.Equal(["tick", "tick", "tick"], _log.Entries);
    }

    [Fact]
    public async Task Jobs_belong_inside_a_feature()
    {
        await using var services = Services();
        await using var scope = services.CreateAsyncScope();

        Assert.Throws<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<IJobs>().Enqueue(new Work("x")));
    }

    [Fact]
    public async Task The_host_runs_work_by_itself_and_finishes_what_is_due_before_it_stops()
    {
        await using var services = new ServiceCollection().AddSingleton(_log).AddMajal(m => m.Module<WorkModule>()).BuildServiceProvider();
        var host = Assert.Single(services.GetServices<IHostedService>());
        await host.StartAsync(Ct);

        await InSliceAsync(services, context => Jobs(context).Schedule(new Work("x"), TimeSpan.FromMilliseconds(50)));
        await WaitForAsync("x");
        var release = new TaskCompletionSource();
        _log.Handle = async (_, _) =>
        {
            await release.Task;
            _log.Add("finished");
            return new Completed(null);
        };
        await InSliceAsync(services, context => Jobs(context).Enqueue(new Work("y")));
        await WaitForAsync("y");
        var stop = host.StopAsync(Ct);
        // A test host does this.
        var again = host.StopAsync(Ct);
        await Task.Delay(50, Ct);
        Assert.False(stop.IsCompleted || again.IsCompleted);
        release.SetResult();
        await Task.WhenAll(stop, again);

        Assert.Contains("finished", _log.Entries);
    }

    private async Task WaitForAsync(string entry)
    {
        for (var i = 0; i < 500 && !_log.Entries.Contains(entry); i++) await Task.Delay(10, Ct);
        Assert.Contains(entry, _log.Entries);
    }

    [Theory]
    [InlineData("0 9 * * *", "Asia/Riyadh", "2026-01-02T06:00:00Z")]
    [InlineData("0 9 * * *", null, "2026-01-01T09:00:00Z")]
    [InlineData("*/10 * * * * *", null, "2026-01-01T08:30:10Z")]
    public void A_schedule_follows_its_time_zone(string cron, string? zone, string next) =>
        Assert.Equal(DateTimeOffset.Parse(next, System.Globalization.CultureInfo.InvariantCulture), new JobSchedule(cron, zone, new Tick()).NextAfter(_clock.GetUtcNow()));

    private sealed class Lost : JobSlice<Tick>
    {
        public override string Name => "Lost";

        public override JobSchedule Schedule => new("0 * * * *", "Mars/Olympus", new Tick());

        protected override Task<SliceResult> HandleAsync(Tick input, SliceContext context, CancellationToken cancellationToken) => Done;
    }

    private sealed class LostModule : IModule
    {
        public static string Name => "lost";

        public static void Describe(IModuleVisitor visitor) => visitor.Job<Lost, Tick>();
    }

    [Fact]
    public void An_unknown_time_zone_stops_the_start()
    {
        var error = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddMajal(m => m.Module<LostModule>()));

        Assert.Contains("lost.Lost", error.Message);
    }
}
