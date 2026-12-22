namespace Majal;

/// <summary>A module: it owns every feature and aggregate in its namespace, and a database schema of its name.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ModuleAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

/// <summary>A module this one may use.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public sealed class DependsOnAttribute<TModule> : Attribute
    where TModule : IModule;

/// <summary>
/// A self-contained slice, on a <c>static partial class</c>: what triggers it (an endpoint request, a job, or an event), who may
/// run it, its input checks and its <see cref="HandleAttribute"/> method.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class FeatureAttribute : Attribute;

/// <summary>Marks the request record of a feature that runs over HTTP.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public abstract class EndpointAttribute(string route) : Attribute
{
    public string Route { get; } = route;
}

public sealed class GetAttribute(string route) : EndpointAttribute(route);

public sealed class PostAttribute(string route) : EndpointAttribute(route);

public sealed class PutAttribute(string route) : EndpointAttribute(route);

public sealed class DeleteAttribute(string route) : EndpointAttribute(route);

/// <summary>
/// Only callers <typeparamref name="TPolicy"/> allows may send this request. An <see cref="IPolicy{TAggregate}"/> is asked
/// about the aggregate that the feature loads.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public sealed class AuthorizeAttribute<TPolicy> : Attribute
    where TPolicy : IAccessRule;

/// <summary>Anyone may send this request.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class PublicAttribute : Attribute;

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
/// Runs the static method when a <typeparamref name="TEvent"/> was raised, before the commit and in the same transaction. A
/// refusal refuses everything the slice did.
/// </summary>
/// <remarks>
/// What follows from an event is the application's own doing, so a reaction sees and changes aggregates outside the caller's
/// scope too. Check in it whatever has to belong together, like a coupon and the branch of the order.
/// </remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class ReactsAttribute<TEvent> : Attribute
    where TEvent : IDomainEvent
{
    /// <summary>In a <see cref="WorkflowAttribute">workflow</see>, the event's property with its id, when several have that type.</summary>
    public string? Id { get; set; }
}

/// <summary>Runs the static method after a <typeparamref name="TEvent"/> was committed, in the background.</summary>
/// <remarks>
/// It runs like a <see cref="JobAttribute">job</see>: as the application itself, at least once, in no particular order, and
/// again later when it throws. A refusal is logged and undoes nothing; use <see cref="ReactsAttribute{TEvent}"/> for what has
/// to succeed together with the event. The event waits as JSON, so a field added to it has to be optional.
/// </remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class OnAttribute<TEvent> : Attribute
    where TEvent : IDomainEvent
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

/// <summary>Implements <typeparamref name="TPort"/>, an interface the module needs from the outside world.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public sealed class AdapterAttribute<TPort> : Attribute
    where TPort : class
{
    /// <summary>One for the whole application instead of one per unit of work.</summary>
    public bool Singleton { get; set; }
}
