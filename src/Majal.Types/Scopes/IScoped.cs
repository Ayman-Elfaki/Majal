using System.Collections.Generic;
using System.Linq;

namespace Majal;

/// <summary>An entity that belongs to one scope (tenant, branch, owner), named by its <see cref="ScopeKeyAttribute"/> property.</summary>
public interface IScoped<out TKey>
{
    /// <summary>Gets the key of the scope the entity belongs to.</summary>
    TKey ScopeKey { get; }
}

/// <summary>The scopes the current caller may see.</summary>
public interface IDataScope<TKey>
{
    /// <summary>Gets whether the caller is limited to <see cref="Keys"/>; an unrestricted caller sees every scope.</summary>
    bool IsRestricted { get; }

    /// <summary>Gets the scopes a restricted caller may see.</summary>
    IReadOnlyCollection<TKey> Keys { get; }
}

/// <summary>A fixed <see cref="IDataScope{TKey}"/>.</summary>
public sealed class DataScope<TKey> : IDataScope<TKey>
{
    private DataScope(bool isRestricted, IReadOnlyCollection<TKey> keys)
    {
        IsRestricted = isRestricted;
        Keys = keys;
    }

    /// <summary>A scope that sees everything, such as for background jobs or hotel-wide staff.</summary>
    public static DataScope<TKey> Unrestricted { get; } = new(false, new TKey[0]);

    /// <summary>A scope limited to <paramref name="keys"/>.</summary>
    public static DataScope<TKey> To(IEnumerable<TKey> keys) => new(true, keys.Distinct().ToArray());

    /// <summary>A scope limited to <paramref name="keys"/>.</summary>
    public static DataScope<TKey> To(params TKey[] keys) => To((IEnumerable<TKey>)keys);

    /// <inheritdoc />
    public bool IsRestricted { get; }

    /// <inheritdoc />
    public IReadOnlyCollection<TKey> Keys { get; }
}

/// <summary>
/// A database context that filters <see cref="IScoped{TKey}"/> entities to its current <see cref="Scope"/>. Implement
/// <see cref="Scope"/> as a public property that reads per-request state (an injected scope), so every query sees the
/// caller's scope.
/// </summary>
public interface IScopedDbContext<TKey>
{
    /// <summary>Gets the scopes the current caller may see.</summary>
    IDataScope<TKey> Scope { get; }
}
