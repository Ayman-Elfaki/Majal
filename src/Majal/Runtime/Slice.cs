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

/// <summary>The generated runner of an endpoint feature.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class EndpointSlice : ISlice
{
    public abstract string Name { get; }

    public abstract string Method { get; }

    public abstract string Route { get; }

    public abstract Type RequestType { get; }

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

    protected virtual bool IsPublic => false;

    protected virtual bool Allows(SliceContext context) => true;

    protected abstract TRequest? Read(FieldReader input);

    protected virtual IEnumerable<Invalid> Validate(TRequest request) => [];

    protected abstract Task<SliceResult> HandleAsync(TRequest input, SliceContext context, CancellationToken cancellationToken);

    public sealed override async Task<SliceResult> RunAsync(Func<Task<FieldReader>> read, SliceContext context, CancellationToken cancellationToken)
    {
        if (!IsPublic)
        {
            if (context.User.Identity?.IsAuthenticated != true) return Unauthenticated.Instance;
            if (!Allows(context)) return new Refused("forbidden", "You are not allowed to do this.", RefusalKind.Forbidden);
        }

        var input = await read();
        var request = input.HasErrors ? null : Read(input);
        if (input.HasErrors || request is null) return new Rejected(input.Errors);
        Invalid[] errors = [.. Validate(request)];
        if (errors.Length > 0) return new Rejected(errors);

        return await SlicePipeline.RunAsync(this, context, () => HandleAsync(request, context, cancellationToken), cancellationToken);
    }
}

/// <summary>The generated runner of a feature that follows an event.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class SubscriberSlice<TEvent> : ISlice
    where TEvent : IDomainEvent
{
    public abstract string Name { get; }

    public bool ReadsOnly => false;

    protected abstract Task<SliceResult> HandleAsync(TEvent input, SliceContext context, CancellationToken cancellationToken);

    public Task<SliceResult> RunAsync(TEvent domainEvent, SliceContext context, CancellationToken cancellationToken) =>
        SlicePipeline.RunAsync(this, context, () => HandleAsync(domainEvent, context, cancellationToken), cancellationToken);
}

internal static class SlicePipeline
{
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
