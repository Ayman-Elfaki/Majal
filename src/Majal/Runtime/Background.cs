using System.ComponentModel;
using Cronos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Majal;

/// <summary>When a job runs by itself, and with what input.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class JobSchedule
{
    private readonly CronExpression _cron;

    public JobSchedule(string cron, string? timeZone, IJob input)
    {
        Cron = cron;
        Input = input;
        TimeZone = timeZone is null ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(timeZone);
        _cron = CronExpression.Parse(cron, cron.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length == 6 ? CronFormat.IncludeSeconds : CronFormat.Standard);
    }

    public string Cron { get; }

    public TimeZoneInfo TimeZone { get; }

    public IJob Input { get; }

    public DateTimeOffset? NextAfter(DateTimeOffset moment) => _cron.GetNextOccurrence(moment, TimeZone);
}

/// <summary>A feature that runs in the background, which is a job or follows an event.</summary>
public sealed class BackgroundFeature
{
    /// <summary>How often a run is repeated at once when somebody else changed or started the same aggregate in between.</summary>
    private const int MaxConflicts = 3;

    private readonly Func<object, SliceContext, CancellationToken, Task<SliceResult>> _run;

    private readonly bool _mayBeRefused;

    internal BackgroundFeature(string name, Type sliceType, Type inputType, JobSchedule? schedule, bool mayBeRefused, Func<object, SliceContext, CancellationToken, Task<SliceResult>> run) =>
        (Name, SliceType, InputType, Schedule, _mayBeRefused, _run) = (name, sliceType, inputType, schedule, mayBeRefused, run);

    /// <summary>The module and the feature, like <c>sales.IssueReceipt</c>. Waiting work is stored under it.</summary>
    public string Name { get; }

    /// <summary>The generated runner, for messages that need a type for each feature.</summary>
    public Type SliceType { get; }

    public Type InputType { get; }

    public JobSchedule? Schedule { get; }

    /// <summary>
    /// Runs it as the application itself. A refusal is its answer, and is only logged, except for a timeout, which nobody would
    /// repeat; an exception means that it should run again later.
    /// </summary>
    /// <param name="prepare">Gets the services of each run before it starts.</param>
    public async Task RunAsync(IServiceScopeFactory scopes, object input, Action<IServiceProvider>? prepare, CancellationToken cancellationToken)
    {
        for (var conflicts = 0; ; conflicts++)
        {
            await using var scope = scopes.CreateAsyncScope();
            var services = scope.ServiceProvider;
            services.ActAsSystem();
            prepare?.Invoke(services);
            var run = services.GetRequiredService<SliceRun>();
            SliceResult result;
            try
            {
                result = await _run(input, new SliceContext(services, Caller.Nobody), cancellationToken);
            }
            catch (Exception exception) when (run.IsCommitted)
            {
                // Running it again would do it twice.
                services.GetRequiredService<ILogger<BackgroundFeature>>().LogError(exception, "{Feature} failed after its work was stored, so it does not run again", Name);
                return;
            }

            if (run.HasConflict)
            {
                if (conflicts < MaxConflicts) continue;
                throw new InvalidOperationException($"{Name} met changes by others {MaxConflicts + 1} times in a row.");
            }

            // Who looked before the other was stored finds it now. If that does not help, it is an answer like any other.
            if (run.IsTaken && conflicts < MaxConflicts) continue;

            switch (result)
            {
                case Refused refused when !_mayBeRefused && refused.Code != SliceContext.AlreadyDone.Code:
                    throw new InvalidOperationException($"{Name} was refused ({refused.Code}): {refused.Message}");
                case Refused refused:
                    // Something that is gone or has moved on is part of life; a rule that says no may be news.
                    services.GetRequiredService<ILogger<BackgroundFeature>>().Log(refused.Kind is RefusalKind.NotFound or RefusalKind.Conflict ? LogLevel.Information : LogLevel.Warning,
                        "{Feature} was refused ({Code}): {Message}", Name, refused.Code, refused.Message);
                    return;
                case Rejected rejected:
                    throw new InvalidOperationException($"{Name} answered {rejected.Errors[0].Message}");
                case Completed or Unauthenticated:
                    return;
            }
        }
    }
}

/// <summary>The features of all modules that run in the background.</summary>
public sealed class BackgroundFeatures : IModuleVisitor
{
    private readonly Dictionary<Type, BackgroundFeature> _bySlice = [];
    private readonly Dictionary<Type, List<BackgroundFeature>> _byInput = [];
    private string _module = "";

    public IReadOnlyCollection<BackgroundFeature> All => _bySlice.Values;

    /// <summary>The feature that a generated runner belongs to.</summary>
    public BackgroundFeature Of(Type sliceType) => _bySlice[sliceType];

    /// <summary>The features that follow an event, or the one that is this job.</summary>
    public IReadOnlyList<BackgroundFeature> ThatTake(Type inputType) => _byInput.GetValueOrDefault(inputType) ?? [];

    void IModuleVisitor.Module<TModule>() => _module = TModule.Name;

    void IModuleVisitor.Subscriber<TSlice, TEvent>() => Add<TEvent>((BackgroundSlice<TEvent>)(object)new TSlice(), null, true);

    void IModuleVisitor.Job<TSlice, TJob>()
    {
        var slice = (JobSlice<TJob>)(object)new TSlice();
        try
        {
            Add(slice, slice.Schedule, slice.MayBeRefused);
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException or CronFormatException)
        {
            throw new InvalidOperationException($"The schedule of {_module}.{slice.Name} cannot be used: {exception.Message}", exception);
        }
    }

    private void Add<TInput>(BackgroundSlice<TInput> slice, JobSchedule? schedule, bool mayBeRefused)
        where TInput : notnull
    {
        var feature = new BackgroundFeature($"{_module}.{slice.Name}", slice.GetType(), typeof(TInput), schedule, mayBeRefused, (input, context, ct) => slice.RunAsync((TInput)input, context, ct));
        if (All.Any(f => f.Name == feature.Name)) throw new InvalidOperationException($"Two features that run in the background are named {feature.Name}.");
        _bySlice.Add(feature.SliceType, feature);
        if (!_byInput.TryGetValue(typeof(TInput), out var features)) _byInput[typeof(TInput)] = features = [];
        features.Add(feature);
    }
}

/// <summary>Work for the background, due right away without a time.</summary>
public sealed record BackgroundWork(BackgroundFeature Feature, object Input, DateTimeOffset? DueAt = null);

/// <summary>
/// Holds the work for the background that this unit of work asks for. The one here keeps it in memory; a messaging package
/// brings one that stores it with the commit.
/// </summary>
public interface IOutbox
{
    void Add(BackgroundWork work);

    /// <summary>Hands the work over, once it is committed. The commit cannot be taken back, so this must not fail.</summary>
    Task PublishAsync();
}

/// <summary>How background work is treated, whatever runs it.</summary>
public sealed class BackgroundOptions
{
    /// <summary>How long work waits after each failure before it runs again. After the last it is given up.</summary>
    public IReadOnlyList<TimeSpan> RetryDelays { get; internal set; } = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)];
}

/// <summary>How far the slice of this scope has come.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class SliceRun
{
    /// <summary>Whether it is running and may ask for work in the background.</summary>
    public bool TakesWork { get; internal set; }

    /// <summary>Whether the commit that is under way finishes the slice; a handler may have committed before.</summary>
    public bool IsFinishing { get; internal set; }

    /// <summary>Whether everything it did is stored.</summary>
    public bool IsCommitted { get; internal set; }

    /// <summary>Whether the commit failed because somebody else was faster.</summary>
    public bool HasConflict { get; internal set; }

    /// <summary>Whether the commit failed because there is one already of what may be there only once.</summary>
    public bool IsTaken { get; internal set; }
}

internal sealed class Jobs(IOutbox outbox, BackgroundFeatures features, SliceRun run, TimeProvider clock) : IJobs
{
    public void Enqueue(IJob job) => Add(job, null);

    public void Schedule(IJob job, TimeSpan delay) => Add(job, clock.GetUtcNow() + delay);

    public void Schedule(IJob job, DateTimeOffset at) => Add(job, at);

    private void Add(IJob job, DateTimeOffset? dueAt)
    {
        if (!run.TakesWork) throw new InvalidOperationException("A job goes out with the commit of a feature, so IJobs works only inside one that may change something, which a GET may not.");
        var feature = features.ThatTake(job.GetType()) is [var found] ? found : throw new InvalidOperationException($"No module of this application has the job {job.GetType()}.");
        outbox.Add(new BackgroundWork(feature, job, dueAt));
    }
}
