using System.Security.Claims;

namespace Majal;

/// <summary>Who the current unit of work runs for.</summary>
public interface ICaller
{
    ClaimsPrincipal User { get; }

    /// <summary>Whether the application acts, on its own or, in a reaction, as a consequence of what the user did. It sees everything.</summary>
    bool IsSystem { get; }

    /// <summary>The user's id, from the name identifier or <c>sub</c> claim.</summary>
    string? Id { get; }
}

/// <summary>
/// Says what the caller may see, for aggregates with a <see cref="ScopeKeyAttribute"/> of type <typeparamref name="TKey"/>.
/// Register one in the services; without it such aggregates cannot be used. The system itself sees everything.
/// </summary>
public interface IScope<TKey>
    where TKey : notnull
{
    Scope<TKey> Current { get; }
}

/// <summary>What a caller may see: everything, or only what belongs to some keys.</summary>
public sealed class Scope<TKey>
    where TKey : notnull
{
    private Scope(bool isAll, IReadOnlyList<TKey> keys) => (IsAll, Keys) = (isAll, keys);

    public static Scope<TKey> All { get; } = new(true, []);

    public bool IsAll { get; }

    public IReadOnlyList<TKey> Keys { get; }

    public static Scope<TKey> Only(params IReadOnlyList<TKey> keys) => new(false, [.. keys]);
}

/// <summary>Everything one slice changes, committed together.</summary>
/// <remarks>Events are followed by reactions and subscribers only inside a feature; a commit by hand just stores.</remarks>
public interface IUnitOfWork
{
    /// <summary>Writes the changes; refuses when somebody else changed one of the aggregates in between.</summary>
    Task<Refused?> CommitAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// A state was saved that came from an older snapshot, which would have lost the changes made since. Go on from the state
/// that <c>Save</c> returned.
/// </summary>
public sealed class StaleSnapshotException(string aggregate, object id)
    : InvalidOperationException($"The {aggregate} {id} was already saved from the same snapshot. Continue from the state Save returned.");
