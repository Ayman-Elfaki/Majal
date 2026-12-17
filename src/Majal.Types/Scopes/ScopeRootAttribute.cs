using System;

namespace Majal;

/// <summary>
/// Marks an entity that is a scope itself, such as the <c>Branch</c> that other entities name in their
/// <see cref="ScopeKeyAttribute"/> <c>BranchId</c>. With EF Core, its own <c>Id</c> is its scope key: a restricted
/// <see cref="IDataScope{TKey}"/> sees, changes and deletes only the rows whose id it holds, and only an unrestricted one
/// adds rows.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ScopeRootAttribute : Attribute
{
    /// <summary>
    /// Gets or sets whether the EF Core integration adds the scope query filter for this entity. Defaults to
    /// <see langword="true"/>.
    /// </summary>
    public bool Filtered { get; set; } = true;
}
