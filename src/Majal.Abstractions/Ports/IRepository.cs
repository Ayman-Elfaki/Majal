using System.ComponentModel;

namespace Majal;

/// <summary>
/// Loads and saves whole aggregates, by their id or by a <see cref="ISpecification{TRow}">specification</see> of what is in
/// their rows. For lists and reports, query the rows instead.
/// </summary>
/// <remarks>Finding is in <see cref="RepositoryExtensions"/>, where C# learns the types of the id and the row from the aggregate.</remarks>
public interface IRepository<TAggregate>
    where TAggregate : class, IAggregate
{
    /// <summary>
    /// Takes an accepted decision into the unit of work, with its events, and returns the state to go on from; a refusal
    /// passes through. Saving a state that does not descend from the latest one throws <see cref="StaleSnapshotException"/>.
    /// </summary>
    Decision<TState> Save<TState>(Decision<TState> decision)
        where TState : class, TAggregate;
}

/// <summary>What a repository does behind <c>FindAsync(id)</c>. A repository of your own implements this too.</summary>
[EditorBrowsable(EditorBrowsableState.Advanced)]
public interface IFindById<TAggregate, TId> : IRepository<TAggregate>
    where TAggregate : class, IAggregate<TId>
    where TId : notnull
{
    /// <summary>What the aggregate is called in the codes of refusals, like <c>order</c>.</summary>
    string Name { get; }

    Task<TAggregate?> FindByIdAsync(TId id, CancellationToken cancellationToken);
}

/// <summary>What a repository does behind <c>FindAsync(specification)</c> and <c>ListAsync</c>. A repository of your own implements this too.</summary>
[EditorBrowsable(EditorBrowsableState.Advanced)]
public interface IFindBySpecification<TAggregate, TRow> : IRepository<TAggregate>
    where TAggregate : class, IAggregate, IStoredAs<TRow>
    where TRow : class, IRow
{
    Task<TAggregate?> FindOnlyAsync(ISpecification<TRow> specification, bool includeHidden, CancellationToken cancellationToken);

    Task<Batch<TAggregate>> FindFirstAsync(ISpecification<TRow> specification, int limit, bool includeHidden, CancellationToken cancellationToken);
}

/// <summary>
/// Finds aggregates. What this unit of work has saved but not committed is found too, as it is now.
/// </summary>
public static class RepositoryExtensions
{
    /// <summary>The aggregate with this id, in any state, also a hidden one.</summary>
    public static Task<TAggregate?> FindAsync<TAggregate, TId>(this IRepository<TAggregate> repository, TId id, CancellationToken cancellationToken = default)
        where TAggregate : class, IAggregate<TId>
        where TId : notnull =>
        repository.As<TAggregate, IFindById<TAggregate, TId>>().FindByIdAsync(id, cancellationToken);

    /// <summary>The only aggregate that matches; throws when several do.</summary>
    public static Task<TAggregate?> FindAsync<TAggregate, TRow>(this IRepository<TAggregate> repository, ISpecification<TRow> specification, CancellationToken cancellationToken = default)
        where TAggregate : class, IAggregate, IStoredAs<TRow>
        where TRow : class, IRow =>
        repository.FindAsync(specification, false, cancellationToken);

    /// <summary>The same, and <paramref name="includeHidden"/> also finds one in a hidden state, like a deleted one.</summary>
    public static Task<TAggregate?> FindAsync<TAggregate, TRow>(this IRepository<TAggregate> repository, ISpecification<TRow> specification, bool includeHidden, CancellationToken cancellationToken = default)
        where TAggregate : class, IAggregate, IStoredAs<TRow>
        where TRow : class, IRow =>
        repository.As<TAggregate, IFindBySpecification<TAggregate, TRow>>().FindOnlyAsync(specification, includeHidden, cancellationToken);

    /// <summary>The first <paramref name="limit"/> aggregates that match, oldest first, and whether there are more.</summary>
    public static Task<Batch<TAggregate>> ListAsync<TAggregate, TRow>(this IRepository<TAggregate> repository, ISpecification<TRow> specification, int limit, CancellationToken cancellationToken = default)
        where TAggregate : class, IAggregate, IStoredAs<TRow>
        where TRow : class, IRow =>
        repository.ListAsync(specification, limit, false, cancellationToken);

    /// <summary>The same, and <paramref name="includeHidden"/> also finds those in hidden states, like deleted ones.</summary>
    public static Task<Batch<TAggregate>> ListAsync<TAggregate, TRow>(this IRepository<TAggregate> repository, ISpecification<TRow> specification, int limit, bool includeHidden, CancellationToken cancellationToken = default)
        where TAggregate : class, IAggregate, IStoredAs<TRow>
        where TRow : class, IRow =>
        repository.As<TAggregate, IFindBySpecification<TAggregate, TRow>>().FindFirstAsync(specification, limit, includeHidden, cancellationToken);

    internal static TFind As<TAggregate, TFind>(this IRepository<TAggregate> repository)
        where TAggregate : class, IAggregate =>
        repository is TFind find ? find : throw new NotSupportedException($"{repository.GetType().Name} cannot find a {typeof(TAggregate).Name} like this. A repository of your own implements {nameof(IFindById<,>)} and {nameof(IFindBySpecification<,>)} too.");
}
