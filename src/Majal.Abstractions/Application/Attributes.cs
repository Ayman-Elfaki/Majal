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
/// A self-contained slice, on a <c>static partial class</c>: what triggers it (an endpoint request, or an event), who may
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

/// <summary>Only callers <typeparamref name="TPolicy"/> allows may send this request.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public sealed class AuthorizeAttribute<TPolicy> : Attribute
    where TPolicy : IPolicy;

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

/// <summary>Runs the static method after a <typeparamref name="TEvent"/> was committed.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class OnAttribute<TEvent> : Attribute
    where TEvent : IDomainEvent;

/// <summary>
/// Loads the aggregate before the handler runs. Declaring the parameter as one state refuses the aggregate in any other.
/// </summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class LoadAttribute : Attribute
{
    /// <summary>The input property with the id; by default the only one of the aggregate's id type.</summary>
    public string? Id { get; set; }

    /// <summary>The input property with the version the caller saw, refused when the aggregate has changed since.</summary>
    public string? Version { get; set; }
}
