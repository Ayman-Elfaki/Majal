using System.ComponentModel;

namespace Majal;

/// <summary>Wraps every slice, for logging, idempotency, feature switches and the like. Runs around handler and commit.</summary>
public interface IBehavior
{
    /// <param name="next">Runs the rest of the slice; call it once at most.</param>
    Task<SliceResult> InvokeAsync(ISlice slice, SliceContext context, Func<Task<SliceResult>> next, CancellationToken cancellationToken);
}

/// <summary>A feature, as behaviors see it.</summary>
public interface ISlice
{
    string Name { get; }

    /// <summary>Whether the slice only reads, so there is nothing to commit.</summary>
    bool ReadsOnly { get; }
}

/// <summary>A field of a request, for documentation.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed record SliceField(string Name, Type Type, bool IsRequired);

/// <summary>The generated runner of an endpoint feature.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class EndpointSlice : ISlice
{
    public abstract string Name { get; }

    public abstract string Method { get; }

    public abstract string Route { get; }

    public abstract Type RequestType { get; }

    public virtual IReadOnlyList<SliceField> Fields => [];

    /// <summary>What it answers when all is well; <see langword="null"/> when that is nothing.</summary>
    public virtual Type? ResponseType => null;

    public virtual bool Creates => false;

    /// <summary>Whether it needs an aggregate that may not exist or be in another state.</summary>
    public virtual bool Loads => false;

    public virtual bool IsPublic => false;

    public virtual bool ReadsOnly => Method == "GET";

    /// <param name="read">Reads the request; it is not called for a caller who may not send it.</param>
    public abstract Task<SliceResult> RunAsync(Func<Task<FieldReader>> read, SliceContext context, CancellationToken cancellationToken);
}

/// <summary>
/// The fixed order of an endpoint feature: authorize, read and validate the request, then handler and commit inside the
/// behaviors, then publish the events.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class EndpointSlice<TRequest> : EndpointSlice
    where TRequest : class
{
    public sealed override Type RequestType => typeof(TRequest);

    protected virtual bool Allows(SliceContext context) => true;

    protected abstract TRequest? Read(FieldReader input);

    protected virtual IEnumerable<Invalid> Validate(TRequest request) => [];

    protected abstract Task<SliceResult> HandleAsync(TRequest input, SliceContext context, CancellationToken cancellationToken);

    public sealed override async Task<SliceResult> RunAsync(Func<Task<FieldReader>> read, SliceContext context, CancellationToken cancellationToken)
    {
        context.Service<Caller>().Become(context.User);
        if (!IsPublic)
        {
            if (context.User.Identity?.IsAuthenticated != true) return Unauthenticated.Instance;
            if (!Allows(context)) return SliceContext.Forbidden;
        }

        var input = await read();
        var request = input.HasErrors ? null : Read(input);
        if (input.HasErrors || request is null) return new Rejected(input.Errors);
        Invalid[] errors = [.. Validate(request)];
        if (errors.Length > 0) return new Rejected(errors);

        return await SlicePipeline.RunAsync(this, context, () => HandleAsync(request, context, cancellationToken), cancellationToken);
    }
}

/// <summary>The generated runner of a feature that an event triggers.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class EventSlice<TEvent> : ISlice
    where TEvent : IDomainEvent
{
    public abstract string Name { get; }

    public bool ReadsOnly => false;

    /// <summary>Only the handler: whoever calls it commits.</summary>
    protected internal abstract Task<SliceResult> HandleAsync(TEvent input, SliceContext context, CancellationToken cancellationToken);
}

/// <summary>Runs in the unit of work that raised the event, before it commits.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class ReactionSlice<TEvent> : EventSlice<TEvent>
    where TEvent : IDomainEvent;

/// <summary>Runs after the commit, as a unit of work of its own.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class SubscriberSlice<TEvent> : EventSlice<TEvent>
    where TEvent : IDomainEvent
{
    public Task<SliceResult> RunAsync(TEvent domainEvent, SliceContext context, CancellationToken cancellationToken) =>
        SlicePipeline.RunAsync(this, context, () => HandleAsync(domainEvent, context, cancellationToken), cancellationToken);
}

internal static class SlicePipeline
{
    /// <summary>More events than one unit of work can sensibly raise: reactions that keep causing each other.</summary>
    private const int MaxEvents = 1000;

    /// <summary>Runs the reactions to every event, and to the events they raise in turn. The first refusal ends it.</summary>
    private static async Task<Refused?> ReactAsync(SliceContext context, CancellationToken cancellationToken)
    {
        var raised = context.Service<DomainEvents>();
        var reactions = context.Service<EventReactions>();
        var outbox = context.Service<IEventOutbox>();
        // What the caller asked for was allowed; what follows from it is the application's own doing, and may reach further.
        using var _ = context.Service<Caller>().ActForUser();
        for (var count = 0; raised.TryTake(out var domainEvent); count++)
        {
            if (count == MaxEvents) throw new InvalidOperationException($"More than {MaxEvents} events in one unit of work, the last a {domainEvent.GetType().Name}: reactions seem to cause each other.");
            foreach (var react in reactions.Of(domainEvent))
            {
                switch (await react(context, domainEvent, cancellationToken))
                {
                    case Refused refused:
                        return refused;
                    case Rejected rejected:
                        throw new InvalidOperationException($"A reaction to {domainEvent.GetType().Name} answered {rejected.Errors[0].Message}");
                    case Completed or Unauthenticated:
                        break;
                }
            }

            outbox.Add(domainEvent);
        }

        return null;
    }

    /// <summary>
    /// A second run would work on the snapshots and events of the first, so only the caller can retry, by sending the request again.
    /// </summary>
    private static Func<Task<SliceResult>> Once(Func<Task<SliceResult>> run, IBehavior behavior)
    {
        var ran = false;
        return () =>
        {
            if (ran) throw new InvalidOperationException($"{behavior.GetType().Name} ran the slice twice; only the caller can retry, by sending the request again.");
            ran = true;
            return run();
        };
    }

    public static async Task<SliceResult> RunAsync(ISlice slice, SliceContext context, Func<Task<SliceResult>> handle, CancellationToken cancellationToken)
    {
        var run = async () =>
        {
            var result = await handle();
            if (result is not Completed || slice.ReadsOnly) return result;
            if (await ReactAsync(context, cancellationToken) is { } refusal) return refusal;
            return context.Services.GetService(typeof(IUnitOfWork)) is IUnitOfWork unit && await unit.CommitAsync(cancellationToken) is { } conflict
                ? conflict
                : result;
        };

        foreach (var behavior in ((IEnumerable<IBehavior>)context.Services.GetService(typeof(IEnumerable<IBehavior>))!).Reverse())
        {
            var next = Once(run, behavior);
            run = () => behavior.InvokeAsync(slice, context, next, cancellationToken);
        }

        var outcome = await run();
        if (outcome is Completed && !slice.ReadsOnly)
        {
            await context.Service<IEventOutbox>().PublishAsync(cancellationToken);
        }

        return outcome;
    }
}
