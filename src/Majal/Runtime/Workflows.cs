using System.ComponentModel;
using Microsoft.Extensions.Logging;

namespace Majal;

/// <summary>What the generated steps of every workflow do.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class WorkflowSteps
{
    /// <summary>Lets the workflow with this id answer an event, or starts it.</summary>
    /// <param name="answer">Asks the workflow; <see langword="null"/> when the event changes nothing.</param>
    /// <param name="start">Makes the workflow when there is none, for events that do.</param>
    public static async Task<SliceResult> AnswerAsync<TWorkflow, TId>(SliceContext context, string name, TId id,
        Func<TWorkflow, IJobs, TimeProvider, Decision<TWorkflow>?> answer, Func<IJobs, TimeProvider, Decision<TWorkflow>?>? start, CancellationToken cancellationToken)
        where TWorkflow : class, IAggregate<TId>
        where TId : notnull
    {
        var (jobs, clock) = (context.Service<IJobs>(), context.Service<TimeProvider>());
        var workflow = await context.Service<IRepository<TWorkflow, TId>>().FindAsync(id, cancellationToken);
        if (workflow is null && start is null)
        {
            // It starts with what it is about, so there never was one, and the event goes on without it.
            context.Service<ILogger<TWorkflow>>().LogInformation("{Step} has nothing to do: there is no workflow for {Id}", name, id);
            return new Completed(null);
        }

        var decision = workflow is null ? start!(jobs, clock) : answer(workflow, jobs, clock);
        if (!decision.HasValue) return new Completed(null);
        return context.Save<TWorkflow, TId, TWorkflow>(decision.Value).IsAccepted(out _, out var refusal) ? new Completed(null) : refusal;
    }
}

/// <summary>Wakes a workflow that has been in its state for too long.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class WorkflowTimeoutSlice<TWorkflow, TId, TRow> : JobSlice<WorkflowTimeout<TWorkflow, TId>>
    where TWorkflow : class, IAggregate<TWorkflow, TId, TRow>
    where TId : notnull
    where TRow : class, IRow
{
    /// <summary>Nobody would wake the workflow again.</summary>
    public sealed override bool MayBeRefused => false;

    protected abstract Decision<TWorkflow> TimeOut(TWorkflow workflow, IJobs jobs, TimeProvider clock);

    protected internal sealed override async Task<SliceResult> HandleAsync(WorkflowTimeout<TWorkflow, TId> input, SliceContext context, CancellationToken cancellationToken)
    {
        var workflow = await context.Service<IRepository<TWorkflow, TId>>().FindAsync(input.Id, cancellationToken);
        // A timer cannot be called off, so most of them come for a workflow that has moved on.
        if (workflow is null || TWorkflow.DeadlineOf(workflow) != input.Deadline) return new Completed(null);

        context.Service<WorkflowTimers>().Fired(typeof(TWorkflow), input.Id, input.Deadline, workflow.GetType());
        // Without its deadline a duration starts over, should the workflow stay.
        var decision = TimeOut(TWorkflow.WithDeadline(workflow, null), context.Service<IJobs>(), context.Service<TimeProvider>());
        return context.Save<TWorkflow, TId, TWorkflow>(decision).IsAccepted(out _, out var refusal) ? new Completed(null) : refusal;
    }
}

/// <summary>The deadlines of the workflows that this unit of work changed. The commit takes their timers along.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class WorkflowTimers
{
    private readonly Dictionary<(Type Workflow, object Id), (IWorkflowTimeout Timeout, Type State)> _timers = [];
    private readonly Dictionary<(Type Workflow, object Id), (DateTimeOffset Deadline, Type State)> _fired = [];

    /// <summary>
    /// Whether the workflow needs a timer even if its row has the deadline already: one was set in this unit of work, or the one
    /// it had is used up, also when a reaction moves the workflow on after its timeout did.
    /// </summary>
    public bool NeedsOne(Type workflow, object id) => _timers.ContainsKey((workflow, id)) || _fired.ContainsKey((workflow, id));

    public void Fired(Type workflow, object id, DateTimeOffset deadline, Type state) => _fired[(workflow, id)] = (deadline, state);

    public void Set(Type workflow, object id, IWorkflowTimeout timeout, Type state) => _timers[(workflow, id)] = (timeout, state);

    public void Remove(Type workflow, object id) => _timers.Remove((workflow, id));

    internal void HandTo(IOutbox outbox, BackgroundFeatures features)
    {
        foreach (var (key, (timeout, state)) in _timers)
        {
            // It would fire at once, and again, and never get anywhere.
            if (_fired.TryGetValue(key, out var fired) && fired == (timeout.Deadline, state))
                throw new InvalidOperationException($"The timeout of {key.Workflow.Name} {key.Id} left it in the state '{state.Name}' without moving its deadline {timeout.Deadline:u}. Move it on, or change the property that holds the moment.");
            var feature = features.ThatTake(timeout.GetType()) is [var found] ? found : throw new InvalidOperationException($"No module of this application has the workflow that waits for {timeout}.");
            outbox.Add(new BackgroundWork(feature, timeout, timeout.Deadline));
        }

        _timers.Clear();
        _fired.Clear();
    }
}
