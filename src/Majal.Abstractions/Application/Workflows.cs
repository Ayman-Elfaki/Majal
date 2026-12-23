using System.ComponentModel;

namespace Majal;

/// <summary>
/// Something that takes longer than one request, like a checkout: a <c>closed partial record</c> whose
/// <see cref="StateAttribute"/> records are its steps. It is an <see cref="AggregateAttribute">aggregate</see> in every way,
/// so features load it, change it and query its rows. In addition it follows events, and does not wait longer than its
/// states allow.
/// </summary>
/// <remarks>
/// <para>Its id is the id of what it is about, like the order, and an event finds it by that. It starts in the commit of
/// what it is about, with a static <see cref="ReactsAttribute{TEvent}"/> method or a feature that calls its factory, so no
/// event can come before it.</para>
/// <para>Its methods only decide. Calls to the outside world belong in features, which do not see what became of the workflow in the
/// meantime. So let one feature make the call and hand the answer to a <see cref="JobAttribute">job</see>, and let that job
/// load the workflow in any state and decide what the answer means there.</para>
/// </remarks>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class WorkflowAttribute : Attribute
{
    /// <summary>Stores who created and last changed it, and when. The columns are on its row, for queries.</summary>
    public bool Auditable { get; set; }
}

/// <summary>
/// Says that a <typeparamref name="TEvent"/> means nothing in this state, or in any state that does not handle it when it is
/// on the workflow itself.
/// </summary>
/// <remarks>
/// The event is not kept for later. Those that <see cref="OnAttribute{TEvent}"/> follows come in no particular order, so make
/// sure that it is not one that came too early.
/// </remarks>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public sealed class IgnoresAttribute<TEvent> : Attribute
    where TEvent : IDomainEvent;

/// <inheritdoc cref="IgnoresAttribute{TEvent}"/>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public sealed class IgnoresAttribute<TEvent1, TEvent2> : Attribute
    where TEvent1 : IDomainEvent
    where TEvent2 : IDomainEvent;

/// <inheritdoc cref="IgnoresAttribute{TEvent}"/>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public sealed class IgnoresAttribute<TEvent1, TEvent2, TEvent3> : Attribute
    where TEvent1 : IDomainEvent
    where TEvent2 : IDomainEvent
    where TEvent3 : IDomainEvent;

/// <inheritdoc cref="IgnoresAttribute{TEvent}"/>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public sealed class IgnoresAttribute<TEvent1, TEvent2, TEvent3, TEvent4> : Attribute
    where TEvent1 : IDomainEvent
    where TEvent2 : IDomainEvent
    where TEvent3 : IDomainEvent
    where TEvent4 : IDomainEvent;

/// <summary>
/// Runs the method of a workflow's state when the workflow has been in it for this long, or at the moment that a property holds.
/// Changes that stay in the state do not prolong it, unless they move that moment.
/// </summary>
/// <remarks>
/// It runs in the background, once each time. When the method stays in the state a duration starts over, for reminders and
/// repeated checks; a moment has to be moved. A refusal counts as a failure and is tried again, as the workflow would wait forever otherwise.
/// </remarks>
[AttributeUsage(AttributeTargets.Method)]
public sealed class TimeoutAttribute : Attribute
{
    /// <summary>After <see cref="Days"/>, <see cref="Hours"/>, <see cref="Minutes"/> and <see cref="Seconds"/> together.</summary>
    public TimeoutAttribute()
    {
    }

    /// <param name="until">The name of a <see cref="DateTimeOffset"/> property; there is no limit while it is <see langword="null"/>.</param>
    public TimeoutAttribute(string until) => Until = until;

    public string? Until { get; }

    public double Days { get; set; }

    public double Hours { get; set; }

    public double Minutes { get; set; }

    public double Seconds { get; set; }
}

/// <summary>How long a workflow may stay in its state: for a while from now, or until a moment.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly record struct Wait(TimeSpan? For, DateTimeOffset? Until);

/// <summary>The input of the job that wakes a workflow. It means nothing once the workflow has another deadline.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IWorkflowTimeout : IJob
{
    DateTimeOffset Deadline { get; }
}

/// <inheritdoc cref="IWorkflowTimeout"/>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed record WorkflowTimeout<TWorkflow, TId>(TId Id, DateTimeOffset Deadline) : IWorkflowTimeout
    where TWorkflow : class, IAggregate<TId>
    where TId : notnull;
