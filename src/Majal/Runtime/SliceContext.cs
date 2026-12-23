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
        var aggregate = await Service<IRepository<TAggregate>>().FindAsync(id, cancellationToken);
        return AnswerFor<TAggregate, TId, TState>(aggregate, expectedVersion, name, state, allows);
    }

    /// <summary>
    /// The only aggregate in the state <typeparamref name="TState"/> that the specification means. Those in other states are
    /// looked for after that: next to an old paid order the open one is found, and without it the answer says what is wrong.
    /// </summary>
    public async Task<Decision<TState>> LoadAsync<TAggregate, TId, TRow, TState>(ISpecification<TRow> specification, long? expectedVersion, string name, string? state, bool isHidden,
        Func<TAggregate, bool>? allows, CancellationToken cancellationToken)
        where TAggregate : class, IAggregate<TId>, IStoredAs<TRow>
        where TId : notnull
        where TRow : class, IRow
        where TState : class, TAggregate
    {
        var repository = Service<IRepository<TAggregate>>();
        var aggregate = await repository.FindAsync(InState(specification, state), isHidden, cancellationToken);
        if (aggregate is null && state is not null) aggregate = (await repository.ListAsync(specification, 1, cancellationToken)).FirstOrDefault();
        return AnswerFor<TAggregate, TId, TState>(aggregate, expectedVersion, name, state, allows);
    }

    /// <summary>The same, and <see langword="null"/> when the specification means none in this state.</summary>
    public async Task<Decision<TState>?> LoadIfAnyAsync<TAggregate, TId, TRow, TState>(ISpecification<TRow> specification, long? expectedVersion, string name, string? state, bool isHidden,
        Func<TAggregate, bool>? allows, CancellationToken cancellationToken)
        where TAggregate : class, IAggregate<TId>, IStoredAs<TRow>
        where TId : notnull
        where TRow : class, IRow
        where TState : class, TAggregate =>
        await Service<IRepository<TAggregate>>().FindAsync(InState(specification, state), isHidden, cancellationToken) is { } found
            ? AnswerFor<TAggregate, TId, TState>(found, expectedVersion, name, state, allows)
            : default(Decision<TState>?);

    /// <summary>
    /// The oldest aggregates in the state <typeparamref name="TState"/> that the specification means, and whether there are more;
    /// refused when the caller may not use one of them.
    /// </summary>
    public async Task<(Batch<TState> Loaded, Refused? Refusal)> LoadBatchAsync<TAggregate, TId, TRow, TState>(ISpecification<TRow> specification, int limit, string? state, bool isHidden,
        Func<TAggregate, bool>? allows, CancellationToken cancellationToken)
        where TAggregate : class, IAggregate<TId>, IStoredAs<TRow>
        where TId : notnull
        where TRow : class, IRow
        where TState : class, TAggregate
    {
        var found = await Service<IRepository<TAggregate>>().ListAsync(InState(specification, state), limit, isHidden, cancellationToken);
        return (new Batch<TState>([.. found.Cast<TState>()], found.HasMore), allows is null || found.All(allows) ? null : Forbidden);
    }

    /// <summary>All of them: a handler that asks for a list would not notice what is missing, so more than the limit are refused.</summary>
    public async Task<(IReadOnlyList<TState> Loaded, Refused? Refusal)> LoadAllAsync<TAggregate, TId, TRow, TState>(ISpecification<TRow> specification, int limit, string name, string? state, bool isHidden,
        Func<TAggregate, bool>? allows, CancellationToken cancellationToken)
        where TAggregate : class, IAggregate<TId>, IStoredAs<TRow>
        where TId : notnull
        where TRow : class, IRow
        where TState : class, TAggregate
    {
        var (loaded, refusal) = await LoadBatchAsync<TAggregate, TId, TRow, TState>(specification, limit, state, isHidden, allows, cancellationToken);
        return (loaded, refusal ?? (loaded.HasMore ? new Refused($"{name}_too_many", $"This is about more than {limit} at once, which is too many.", RefusalKind.Conflict) : null));
    }

    /// <summary>Whether a feature may know of it: a hidden one is only there for who asks for its very state.</summary>
    private static bool IsFor<TAggregate, TId, TState>(TAggregate aggregate)
        where TAggregate : class, IAggregate<TId>
        where TId : notnull
        where TState : class, TAggregate =>
        !aggregate.IsHidden || (aggregate is TState && typeof(TState) != typeof(TAggregate));

    internal static Decision<TState> AnswerFor<TAggregate, TId, TState>(TAggregate? aggregate, long? expectedVersion, string name, string? state, Func<TAggregate, bool>? allows)
        where TAggregate : class, IAggregate<TId>
        where TId : notnull
        where TState : class, TAggregate => aggregate switch
    {
        null => NotFound(name),
        _ when !IsFor<TAggregate, TId, TState>(aggregate) => NotFound(name),
        _ when allows?.Invoke(aggregate) == false => Forbidden,
        _ when expectedVersion is { } version && aggregate.Version != version => Changed,
        TState found => new Accepted<TState>(found, []),
        _ => new Refused($"{name}_not_{state}", $"The {name.Replace('_', ' ')} is not {state?.Replace('_', ' ')}.", RefusalKind.Conflict),
    };

    private static Refused NotFound(string name) => new($"{name}_not_found", $"There is no such {name.Replace('_', ' ')}.", RefusalKind.NotFound);

    private static ISpecification<TRow> InState<TRow>(ISpecification<TRow> specification, string? state)
        where TRow : class, IRow =>
        state is null ? specification : new StateSpecification<TRow>(specification, state);

    public Decision<TState> Save<TAggregate, TId, TState>(Decision<TState> decision)
        where TAggregate : class, IAggregate<TId>
        where TId : notnull
        where TState : class, TAggregate =>
        Service<IRepository<TAggregate>>().Save(decision);

    /// <summary>What the slice answers for the aggregate it saved: the id of a new one, and nothing for one that was there.</summary>
    /// <remarks>However often this unit of work saves a new one, its first commit is version 1.</remarks>
    public static SliceResult Saved<TAggregate, TId>(TAggregate saved)
        where TAggregate : class, IAggregate<TId>
        where TId : notnull =>
        saved.Version == 1 ? new Completed(new CreatedId<TId>(saved.Id), Created: true) : new Completed(null);

    /// <summary>The same with an answer of the feature's own.</summary>
    public static SliceResult Saved<TAggregate, TId>(TAggregate saved, object? body)
        where TAggregate : class, IAggregate<TId>
        where TId : notnull =>
        new Completed(body, Created: saved.Version == 1);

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
