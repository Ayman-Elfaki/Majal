using System.Reflection;

namespace Majal;

public static class RepositoryChanges
{
    /// <summary>
    /// Loads the aggregate, decides, and saves what was decided. The state that <paramref name="change"/> takes is the one it
    /// has to be in, like <c>(Order.Open order) => order.Cancel(reason)</c>. It is refused as in a feature that loads it: when
    /// it does not exist, or is in another state.
    /// </summary>
    /// <returns>Why nothing was changed, or <see langword="null"/>. It is not committed: the feature that called does that.</returns>
    public static async Task<Refused?> ChangeAsync<TAggregate, TId, TState, TNext>(this IRepository<TAggregate> repository, TId id,
        Func<TState, Decision<TNext>> change, CancellationToken cancellationToken = default)
        where TAggregate : class, IAggregate<TId>
        where TId : notnull
        where TState : class, TAggregate
        where TNext : class, TAggregate
    {
        var store = repository.As<TAggregate, IFindById<TAggregate, TId>>();
        var found = SliceContext.AnswerFor<TAggregate, TId, TState>(await store.FindByIdAsync(id, cancellationToken), null, store.Name, StateName<TState>.Value, null);
        return repository.Save(found.Then(change)).Refusal;
    }

    private static class StateName<TState>
    {
        /// <summary>Nothing for an aggregate in any state.</summary>
        public static readonly string? Value = typeof(TState).GetCustomAttribute<StateAttribute>()?.Name;
    }
}
