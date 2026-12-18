using System;

namespace Majal;

/// <summary>
/// Marks an id property (or a list of ids) that points to another entity without a navigation, as aggregates
/// reference each other: <c>[References&lt;Branch&gt;] public Guid BranchId { get; private set; }</c>.
/// </summary>
/// <remarks>
/// With Majal's EF Core integration, a single id is indexed (unless an index already starts with it, or
/// <see cref="Indexed"/> is <see langword="false"/>), and <c>EnsureReferencesExistAsync</c> checks every marked property
/// of an entity in one call. No foreign key constraint is created, so the referenced entity can live in another module
/// or schema.
/// </remarks>
[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class ReferencesAttribute(Type entityType) : Attribute
{
    /// <summary>Gets the referenced entity type.</summary>
    public Type EntityType { get; } = entityType;

    /// <summary>Gets or sets whether the id gets an index. Defaults to <see langword="true"/>.</summary>
    public bool Indexed { get; set; } = true;
}

/// <summary>
/// Marks an id property (or a list of ids) that points to a <typeparamref name="TEntity"/> without a navigation.
/// See <see cref="ReferencesAttribute"/>.
/// </summary>
/// <typeparam name="TEntity">The referenced entity type.</typeparam>
[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class ReferencesAttribute<TEntity> : Attribute
    where TEntity : class
{
    /// <summary>Gets the referenced entity type.</summary>
    public Type EntityType => typeof(TEntity);

    /// <summary>Gets or sets whether the id gets an index. Defaults to <see langword="true"/>.</summary>
    public bool Indexed { get; set; } = true;
}
