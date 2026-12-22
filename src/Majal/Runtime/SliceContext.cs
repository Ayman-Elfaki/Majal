using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;

namespace Majal;

/// <summary>What a running slice can reach: the scope's services and the caller.</summary>
public sealed class SliceContext(IServiceProvider services, ClaimsPrincipal user)
{
    public IServiceProvider Services { get; } = services;

    public ClaimsPrincipal User { get; } = user;

    public T Service<T>()
        where T : notnull =>
        typeof(T) == typeof(ClaimsPrincipal) ? (T)(object)User : Services.GetRequiredService<T>();

    /// <summary>Whether the policy allows the caller. Policies need no registration.</summary>
    public bool Allows<TPolicy>()
        where TPolicy : IPolicy =>
        ActivatorUtilities.GetServiceOrCreateInstance<TPolicy>(Services).Allows(User);

    /// <summary>
    /// The aggregate in the state <typeparamref name="TState"/>; refused when it does not exist, has changed since
    /// <paramref name="expectedVersion"/>, or is in another state.
    /// </summary>
    public async Task<Decision<TState>> LoadAsync<TAggregate, TId, TState>(TId id, long? expectedVersion, string name, string? state,
        CancellationToken cancellationToken)
        where TAggregate : class, IAggregate<TId>
        where TId : notnull
        where TState : class, TAggregate
    {
        var aggregate = await Service<IRepository<TAggregate, TId>>().FindAsync(id, cancellationToken);
        return aggregate switch
        {
            null => new Refused($"{name}_not_found", $"There is no such {name.Replace('_', ' ')}.", RefusalKind.NotFound),
            _ when expectedVersion is { } version && aggregate.Version != version => Changed,
            TState found => new Accepted<TState>(found, []),
            _ => new Refused($"{name}_not_{state}", $"The {name.Replace('_', ' ')} is not {state?.Replace('_', ' ')}.", RefusalKind.Conflict),
        };
    }

    public Decision<TState> Save<TAggregate, TId, TState>(Decision<TState> decision)
        where TAggregate : class, IAggregate<TId>
        where TId : notnull
        where TState : class, TAggregate =>
        Service<IRepository<TAggregate, TId>>().Save(decision);

    /// <summary>Somebody else changed the aggregate first.</summary>
    public static Refused Changed { get; } =
        new("concurrency", "Somebody else changed this in the meantime. Reload it and try again.", RefusalKind.Conflict);
}
