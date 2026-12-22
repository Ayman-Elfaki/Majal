using Majal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Majal
{
    /// <summary>
    /// Runs background work in this process and keeps what waits in memory: a crash or a restart loses it, and every instance
    /// of the application runs the schedules for itself. Add a messaging package for more than that.
    /// </summary>
    internal sealed class InMemoryRunner : BackgroundService
    {
        private const int MaxAtOnce = 8;

        private readonly Lock _gate = new();
        private readonly PriorityQueue<Item, (DateTimeOffset DueAt, long Order)> _waiting = new();
        private readonly HashSet<Task> _running = [];
        private readonly CancellationTokenSource _abort = new();
        private readonly IServiceScopeFactory _scopes;
        private readonly BackgroundOptions _options;
        private readonly TimeProvider _clock;
        private readonly ILogger<InMemoryRunner> _logger;
        private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Task? _stopped;
        private long _order;

        public InMemoryRunner(IServiceScopeFactory scopes, BackgroundFeatures features, BackgroundOptions options, TimeProvider clock, ILogger<InMemoryRunner> logger)
        {
            (_scopes, _options, _clock, _logger) = (scopes, options, clock, logger);
            foreach (var feature in features.All.Where(f => f.Schedule is not null)) AddNext(feature);
        }

        /// <summary>Gets every attempt that failed, for tests, which would only find it in the log.</summary>
        internal Action<BackgroundFeature, Exception>? Failed { get; set; }

        public void Add(BackgroundWork work) => Add(new Item(work.Feature, work.Input, 1, IsScheduled: false), work.DueAt ?? _clock.GetUtcNow());

        /// <summary>
        /// Runs what is due, and what that work asks for in turn, until nothing is due and nothing runs. Work that the hosted
        /// loop has taken already is waited for too.
        /// </summary>
        public async Task RunDueAsync()
        {
            while (true)
            {
                Task[] running;
                lock (_gate)
                {
                    StartDue();
                    running = [.. _running];
                }

                if (running.Length == 0) return;
                await Task.WhenAny(running);
            }
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                Task changed;
                TimeSpan? wait = null;
                lock (_gate)
                {
                    StartDue();
                    if (_changed.Task.IsCompleted) _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    changed = _changed.Task;
                    // When all places are taken, the next one to finish changes something.
                    if (_running.Count < MaxAtOnce && _waiting.TryPeek(out _, out var next)) wait = next.DueAt - _clock.GetUtcNow();
                }

                using var delay = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                // A timer cannot wait longer than some weeks; it then just looks again.
                var timer = wait is { } time ? Task.Delay(time < TimeSpan.Zero ? TimeSpan.Zero : time < MaxWait ? time : MaxWait, _clock, delay.Token) : Task.Delay(Timeout.InfiniteTimeSpan, delay.Token);
                await Task.WhenAny(changed, timer);
                await delay.CancelAsync();
            }
        }

        private static readonly TimeSpan MaxWait = TimeSpan.FromDays(1);

        /// <summary>Finishes what is due, as long as the host waits, and says what is lost.</summary>
        /// <remarks>
        /// A test host stops the application twice at once, and disposes the services after the faster one: both have to wait
        /// for the same end.
        /// </remarks>
        public override Task StopAsync(CancellationToken cancellationToken)
        {
            lock (_gate) return _stopped ??= StopOnceAsync(cancellationToken);
        }

        private async Task StopOnceAsync(CancellationToken cancellationToken)
        {
            await Task.Yield();
            await base.StopAsync(cancellationToken);
            try
            {
                await RunDueAsync().WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                await _abort.CancelAsync();
            }

            lock (_gate)
            {
                var lost = _waiting.UnorderedItems.Where(i => !i.Element.IsScheduled).GroupBy(i => i.Element.Feature.Name).Select(g => $"{g.Count()} x {g.Key}").ToList();
                if (_running.Count > 0) lost.Add($"{_running.Count} running");
                if (lost.Count > 0) _logger.LogWarning("The application stops and loses background work that is only in memory: {Work}", string.Join(", ", lost));
            }
        }

        public override void Dispose()
        {
            _abort.Dispose();
            base.Dispose();
        }

        private void Add(Item item, DateTimeOffset dueAt)
        {
            lock (_gate)
            {
                _waiting.Enqueue(item, (dueAt, _order++));
                _changed.TrySetResult();
            }
        }

        /// <summary>The next occurrence is added when one is done, so a job never overlaps with itself.</summary>
        private void AddNext(BackgroundFeature feature)
        {
            if (feature.Schedule!.NextAfter(_clock.GetUtcNow()) is { } next) Add(new Item(feature, feature.Schedule.Input, 1, IsScheduled: true), next);
        }

        private void StartDue()
        {
            while (_running.Count < MaxAtOnce && _waiting.TryPeek(out var item, out var next) && next.DueAt <= _clock.GetUtcNow())
            {
                _waiting.Dequeue();
                // Started outside of this lock, and done only once it is in the list.
                var run = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _running.Add(run.Task);
                _ = Task.Run(() => RunAsync(item, run));
            }
        }

        private async Task RunAsync(Item item, TaskCompletionSource run)
        {
            try
            {
                await item.Feature.RunAsync(_scopes, item.Input, null, _abort.Token);
            }
            catch (Exception exception)
            {
                Failed?.Invoke(item.Feature, exception);
                if (item.Attempt <= _options.RetryDelays.Count)
                {
                    var delay = _options.RetryDelays[item.Attempt - 1];
                    _logger.LogWarning(exception, "{Feature} failed on attempt {Attempt} and runs again in {Delay}", item.Feature.Name, item.Attempt, delay);
                    Add(item with { Attempt = item.Attempt + 1 }, _clock.GetUtcNow() + delay);
                    item = item with { IsScheduled = false };
                }
                else
                {
                    _logger.LogError(exception, "{Feature} failed on attempt {Attempt} and is given up", item.Feature.Name, item.Attempt);
                }
            }

            // After a failure the next occurrence waits for the last attempt.
            if (item.IsScheduled) AddNext(item.Feature);
            lock (_gate)
            {
                _running.Remove(run.Task);
                _changed.TrySetResult();
            }

            run.SetResult();
        }

        /// <param name="IsScheduled">Whether it is an occurrence of a schedule, which the next one follows.</param>
        private sealed record Item(BackgroundFeature Feature, object Input, int Attempt, bool IsScheduled);
    }

    internal sealed class InMemoryOutbox(InMemoryRunner runner) : IOutbox
    {
        private readonly List<BackgroundWork> _pending = [];

        public void Add(BackgroundWork work) => _pending.Add(work);

        public Task PublishAsync()
        {
            foreach (var work in _pending) runner.Add(work);
            _pending.Clear();
            return Task.CompletedTask;
        }
    }
}

namespace Microsoft.Extensions.DependencyInjection
{
    public static class MajalBackgroundExtensions
    {
        /// <summary>
        /// Runs the background work that is due, and what follows from it, and returns when all of it is done. For tests, and
        /// for programs that start no host. It is for the runner in memory only, whose clock is the registered
        /// <see cref="TimeProvider"/>.
        /// </summary>
        public static Task RunDueWorkAsync(this IServiceProvider services) => services.GetRequiredService<InMemoryRunner>().RunDueAsync();
    }
}
