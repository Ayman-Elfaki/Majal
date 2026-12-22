namespace Majal;

/// <summary>Loads and saves whole aggregates. For lists and reports, query the rows instead.</summary>
public interface IRepository<TAggregate, TId>
    where TAggregate : class, IAggregate<TId>
    where TId : notnull
{
    Task<TAggregate?> FindAsync(TId id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes an accepted decision into the unit of work, with its events, and returns the state to go on from; a refusal
    /// passes through. Saving a state that does not descend from the latest one throws <see cref="StaleSnapshotException"/>.
    /// </summary>
    Decision<TState> Save<TState>(Decision<TState> decision)
        where TState : class, TAggregate;
}

/// <summary>Everything one slice changes, committed together.</summary>
public interface IUnitOfWork
{
    /// <summary>Writes the changes; refuses when somebody else changed one of the aggregates in between.</summary>
    Task<Refused?> CommitAsync(CancellationToken cancellationToken = default);
}

/// <summary>The events of the current unit of work, published once it has committed.</summary>
public interface IEventOutbox
{
    void Add(IDomainEvent domainEvent);

    Task PublishAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// A state was saved that came from an older snapshot, which would have lost the changes made since. Go on from the state
/// that <c>Save</c> returned.
/// </summary>
public sealed class StaleSnapshotException(string aggregate, object id)
    : InvalidOperationException($"The {aggregate} {id} was already saved from the same snapshot. Continue from the state Save returned.");
