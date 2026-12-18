using System;

namespace Majal;

/// <summary>
/// Marks the property that scopes an entity to a tenant, branch or owner, such as <c>BranchId</c> or
/// <c>CustomerId</c>. Majal implements <see cref="IScoped{TKey}"/> on the entity, and with EF Core a context that
/// implements <see cref="IScopedDbContext{TKey}"/> filters the entity to the keys in its current
/// <see cref="IDataScope{TKey}"/>. A nullable key means rows without one apply everywhere: they are visible only to an
/// unrestricted scope.
/// </summary>
[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class ScopeKeyAttribute : Attribute
{
    /// <summary>
    /// Gets or sets whether the EF Core integration adds the scope query filter for this entity. Turn it off for an
    /// owner key that you check per query (<c>GetOwnedAsync</c>) rather than filter globally. Defaults to
    /// <see langword="true"/>.
    /// </summary>
    public bool Filtered { get; set; } = true;
}
