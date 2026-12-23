namespace Majal;

/// <summary>A module: it owns every feature and aggregate in its namespace, and a database schema of its name.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ModuleAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

/// <summary>The modules this one may use.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public sealed class DependsOnAttribute<TModule> : Attribute
    where TModule : IModule;

/// <inheritdoc cref="DependsOnAttribute{TModule}"/>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public sealed class DependsOnAttribute<TModule1, TModule2> : Attribute
    where TModule1 : IModule
    where TModule2 : IModule;

/// <inheritdoc cref="DependsOnAttribute{TModule}"/>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public sealed class DependsOnAttribute<TModule1, TModule2, TModule3> : Attribute
    where TModule1 : IModule
    where TModule2 : IModule
    where TModule3 : IModule;

/// <inheritdoc cref="DependsOnAttribute{TModule}"/>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public sealed class DependsOnAttribute<TModule1, TModule2, TModule3, TModule4> : Attribute
    where TModule1 : IModule
    where TModule2 : IModule
    where TModule3 : IModule
    where TModule4 : IModule;

/// <summary>
/// A feature that runs over HTTP, on a <c>static partial class</c>: a self-contained slice with a record named <c>Request</c>, input
/// checks and a <see cref="HandleAttribute"/> method. The attribute also says who may send the request, as an endpoint that says
/// nothing about it should not exist.
/// </summary>
/// <remarks>
/// Every policy has to allow the caller. An <see cref="IPolicy{TAggregate}"/> is asked about the aggregate that the feature loads.
/// Use <see cref="Anyone"/> for what is public.
/// </remarks>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public abstract class EndpointAttribute : Attribute
{
    /// <summary>Only the verbs here derive from it, as the generator knows no others.</summary>
    private protected EndpointAttribute(string route) => Route = route;

    public string Route { get; }
}

/// <inheritdoc/>
public sealed class GetAttribute<TPolicy>(string route) : EndpointAttribute(route)
    where TPolicy : IAccessRule;

/// <inheritdoc/>
public sealed class GetAttribute<TPolicy1, TPolicy2>(string route) : EndpointAttribute(route)
    where TPolicy1 : IRestriction
    where TPolicy2 : IRestriction;

/// <inheritdoc/>
public sealed class GetAttribute<TPolicy1, TPolicy2, TPolicy3>(string route) : EndpointAttribute(route)
    where TPolicy1 : IRestriction
    where TPolicy2 : IRestriction
    where TPolicy3 : IRestriction;

/// <inheritdoc/>
public sealed class PostAttribute<TPolicy>(string route) : EndpointAttribute(route)
    where TPolicy : IAccessRule;

/// <inheritdoc/>
public sealed class PostAttribute<TPolicy1, TPolicy2>(string route) : EndpointAttribute(route)
    where TPolicy1 : IRestriction
    where TPolicy2 : IRestriction;

/// <inheritdoc/>
public sealed class PostAttribute<TPolicy1, TPolicy2, TPolicy3>(string route) : EndpointAttribute(route)
    where TPolicy1 : IRestriction
    where TPolicy2 : IRestriction
    where TPolicy3 : IRestriction;

/// <inheritdoc/>
public sealed class PutAttribute<TPolicy>(string route) : EndpointAttribute(route)
    where TPolicy : IAccessRule;

/// <inheritdoc/>
public sealed class PutAttribute<TPolicy1, TPolicy2>(string route) : EndpointAttribute(route)
    where TPolicy1 : IRestriction
    where TPolicy2 : IRestriction;

/// <inheritdoc/>
public sealed class PutAttribute<TPolicy1, TPolicy2, TPolicy3>(string route) : EndpointAttribute(route)
    where TPolicy1 : IRestriction
    where TPolicy2 : IRestriction
    where TPolicy3 : IRestriction;

/// <inheritdoc/>
public sealed class DeleteAttribute<TPolicy>(string route) : EndpointAttribute(route)
    where TPolicy : IAccessRule;

/// <inheritdoc/>
public sealed class DeleteAttribute<TPolicy1, TPolicy2>(string route) : EndpointAttribute(route)
    where TPolicy1 : IRestriction
    where TPolicy2 : IRestriction;

/// <inheritdoc/>
public sealed class DeleteAttribute<TPolicy1, TPolicy2, TPolicy3>(string route) : EndpointAttribute(route)
    where TPolicy1 : IRestriction
    where TPolicy2 : IRestriction
    where TPolicy3 : IRestriction;

/// <summary>A static method that takes the request and returns its <see cref="Invalid"/> fields, for checks across fields.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ValidateAttribute : Attribute;

/// <summary>
/// The static method that does the work of a feature. Returning a <see cref="Decision{T}"/> saves the new state and
/// publishes its events; anything else is the response.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class HandleAttribute : Attribute;

/// <summary>A static method that makes the response from the saved state of a feature that returns a decision.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class RespondAttribute : Attribute;

/// <summary>
/// Runs when a <typeparamref name="TEvent"/> was raised, before the commit and in the same transaction. A refusal refuses everything
/// the slice did. On a <c>static partial class</c> it makes a feature for one event, whose <see cref="HandleAttribute"/> method does
/// the work. On a method it makes a step of a <see cref="WorkflowAttribute">workflow</see>, and can name several events.
/// </summary>
/// <remarks>
/// What follows from an event is the application's own doing, so a reaction sees and changes aggregates outside the caller's
/// scope too. Check in it whatever has to belong together, like a coupon and the branch of the order.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false, AllowMultiple = true)]
public sealed class ReactsAttribute<TEvent> : Attribute
    where TEvent : IDomainEvent
{
    /// <summary>In a <see cref="WorkflowAttribute">workflow</see>, the event's property with its id, when several have that type.</summary>
    public string? Id { get; set; }
}

/// <inheritdoc cref="ReactsAttribute{TEvent}"/>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false, AllowMultiple = true)]
public sealed class ReactsAttribute<TEvent1, TEvent2> : Attribute
    where TEvent1 : IDomainEvent
    where TEvent2 : IDomainEvent
{
    /// <summary>In a <see cref="WorkflowAttribute">workflow</see>, the event's property with its id, when several have that type.</summary>
    public string? Id { get; set; }
}

/// <inheritdoc cref="ReactsAttribute{TEvent}"/>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false, AllowMultiple = true)]
public sealed class ReactsAttribute<TEvent1, TEvent2, TEvent3> : Attribute
    where TEvent1 : IDomainEvent
    where TEvent2 : IDomainEvent
    where TEvent3 : IDomainEvent
{
    /// <summary>In a <see cref="WorkflowAttribute">workflow</see>, the event's property with its id, when several have that type.</summary>
    public string? Id { get; set; }
}

/// <inheritdoc cref="ReactsAttribute{TEvent}"/>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false, AllowMultiple = true)]
public sealed class ReactsAttribute<TEvent1, TEvent2, TEvent3, TEvent4> : Attribute
    where TEvent1 : IDomainEvent
    where TEvent2 : IDomainEvent
    where TEvent3 : IDomainEvent
    where TEvent4 : IDomainEvent
{
    /// <summary>In a <see cref="WorkflowAttribute">workflow</see>, the event's property with its id, when several have that type.</summary>
    public string? Id { get; set; }
}

/// <summary>
/// Runs after a <typeparamref name="TEvent"/> was committed, in the background. On a <c>static partial class</c> it makes a feature for
/// one event, whose <see cref="HandleAttribute"/> method does the work. On a method it makes a step of a
/// <see cref="WorkflowAttribute">workflow</see>, and can name several events.
/// </summary>
/// <remarks>
/// It runs like a <see cref="JobAttribute">job</see>: as the application itself, at least once, in no particular order, and
/// again later when it throws. A refusal is logged and undoes nothing; use <see cref="ReactsAttribute{TEvent}"/> for what has
/// to succeed together with the event. The event waits as JSON, so a field added to it has to be optional.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false, AllowMultiple = true)]
public sealed class OnAttribute<TEvent> : Attribute
    where TEvent : IDomainEvent
{
    /// <summary>In a <see cref="WorkflowAttribute">workflow</see>, the event's property with its id, when several have that type.</summary>
    public string? Id { get; set; }
}

/// <inheritdoc cref="OnAttribute{TEvent}"/>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false, AllowMultiple = true)]
public sealed class OnAttribute<TEvent1, TEvent2> : Attribute
    where TEvent1 : IDomainEvent
    where TEvent2 : IDomainEvent
{
    /// <summary>In a <see cref="WorkflowAttribute">workflow</see>, the event's property with its id, when several have that type.</summary>
    public string? Id { get; set; }
}

/// <inheritdoc cref="OnAttribute{TEvent}"/>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false, AllowMultiple = true)]
public sealed class OnAttribute<TEvent1, TEvent2, TEvent3> : Attribute
    where TEvent1 : IDomainEvent
    where TEvent2 : IDomainEvent
    where TEvent3 : IDomainEvent
{
    /// <summary>In a <see cref="WorkflowAttribute">workflow</see>, the event's property with its id, when several have that type.</summary>
    public string? Id { get; set; }
}

/// <inheritdoc cref="OnAttribute{TEvent}"/>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false, AllowMultiple = true)]
public sealed class OnAttribute<TEvent1, TEvent2, TEvent3, TEvent4> : Attribute
    where TEvent1 : IDomainEvent
    where TEvent2 : IDomainEvent
    where TEvent3 : IDomainEvent
    where TEvent4 : IDomainEvent
{
    /// <summary>In a <see cref="WorkflowAttribute">workflow</see>, the event's property with its id, when several have that type.</summary>
    public string? Id { get; set; }
}

/// <summary>
/// Loads the aggregate before the handler runs. Declaring the parameter as one state refuses the aggregate in any other. When
/// the id is optional the parameter has to be too, and it is <see langword="null"/> without an id.
/// </summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class LoadAttribute : Attribute
{
    /// <summary>The input property with the id; by default the only one of the aggregate's id type.</summary>
    public string? Id { get; set; }

    /// <summary>The input property with the version the caller saw, refused when the aggregate has changed since.</summary>
    public string? Version { get; set; }
}

/// <summary>
/// Loads what the specification means, for what is not known by its id. The specification's parameters are filled from the
/// input's properties of the same name and type, and <see cref="ICaller"/>, <see cref="System.Security.Claims.ClaimsPrincipal"/>
/// and <see cref="TimeProvider"/> from the running feature.
/// </summary>
/// <remarks>
/// On a parameter that is one aggregate or state, exactly one may match in that state. When none does it is refused, or
/// <see langword="null"/> if the parameter is optional. On an <see cref="IReadOnlyList{T}"/> of them, it is all that match, and
/// more than <see cref="Limit"/> are refused. On a <see cref="Batch{T}"/> it is the first of them, and whether there are more.
/// </remarks>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class LoadAttribute<TSpecification> : Attribute
    where TSpecification : ISpecification
{
    /// <summary>The input property with the version the caller saw, refused when the aggregate has changed since. Not for a list.</summary>
    public string? Version { get; set; }

    /// <summary>How many a list or a batch may have at most; the oldest come first.</summary>
    public int Limit { get; set; }
}

/// <summary>A type that other modules may use. Everything else in a module is its own business.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface | AttributeTargets.Enum | AttributeTargets.Delegate, Inherited = false)]
public sealed class ExposedAttribute : Attribute;

/// <summary>Domain logic that belongs to no single aggregate. It takes ports and other domain services, never infrastructure.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class DomainServiceAttribute : Attribute;

/// <summary>A service of the application, one per unit of work.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ServiceAttribute : Attribute
{
    /// <summary>One for the whole application instead.</summary>
    public bool Singleton { get; set; }
}

/// <summary>The service that implements <typeparamref name="TPort"/>, an interface the module needs from the outside world.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public sealed class ServiceAttribute<TPort> : Attribute
    where TPort : class
{
    /// <summary>One for the whole application instead of one per unit of work.</summary>
    public bool Singleton { get; set; }
}
