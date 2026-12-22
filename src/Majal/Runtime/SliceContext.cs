using System.ComponentModel;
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

    /// <summary>Whether the policy allows the caller on this aggregate.</summary>
    public bool Allows<TPolicy, TAggregate>(TAggregate aggregate)
        where TPolicy : IPolicy<TAggregate>
        where TAggregate : class =>
        ActivatorUtilities.GetServiceOrCreateInstance<TPolicy>(Services).Allows(User, aggregate);

    /// <summary>
    /// The aggregate in the state <typeparamref name="TState"/>; refused when it does not exist or is hidden, when the caller
    /// may not use it, when it has changed since <paramref name="expectedVersion"/>, or when it is in another state.
    /// </summary>
    /// <param name="allows">Asked first, so that a stranger does not learn the state from the refusal.</param>
    public async Task<Decision<TState>> LoadAsync<TAggregate, TId, TState>(TId id, long? expectedVersion, string name, string? state,
        Func<TAggregate, bool>? allows, CancellationToken cancellationToken)
        where TAggregate : class, IAggregate<TId>
        where TId : notnull
        where TState : class, TAggregate
    {
        var aggregate = await Service<IRepository<TAggregate, TId>>().FindAsync(id, cancellationToken);
        return aggregate switch
        {
            null or { IsHidden: true } when aggregate is not TState || typeof(TState) == typeof(TAggregate) => new Refused($"{name}_not_found", $"There is no such {name.Replace('_', ' ')}.", RefusalKind.NotFound),
            _ when allows?.Invoke(aggregate) == false => Forbidden,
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

    /// <summary>What the slice answers for the answer of a query.</summary>
    public static SliceResult Answered<T>(Answer<T> answer)
        where T : class => answer.Value switch
    {
        null => new Refused("not_found", "There is no such thing.", RefusalKind.NotFound),
        Refused refused => refused,
        Invalid invalid => new Rejected([invalid]),
        var value => new Completed(value),
    };

    public static Refused Forbidden { get; } = new("forbidden", "You are not allowed to do this.", RefusalKind.Forbidden);

    /// <summary>A message came twice, and the first time was enough.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Refused AlreadyDone { get; } = new("already_done", "This was done before, by another instance or an earlier attempt.", RefusalKind.Conflict);

    /// <summary>An aggregate with this id is stored already.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Refused Exists(string name) => new($"{name}_exists", $"There is such a {name.Replace('_', ' ')} already.", RefusalKind.Conflict);

    /// <summary>Somebody else changed the aggregate first.</summary>
    public static Refused Changed { get; } =
        new("concurrency", "Somebody else changed this in the meantime. Reload it and try again.", RefusalKind.Conflict);
}
