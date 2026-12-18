using System;

namespace Majal;

/// <summary>
/// Marks an entity as an aggregate root that raises domain events of type <typeparamref name="TDomainEvent"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class AggregateAttribute<TDomainEvent> : Attribute;

/// <summary>
/// Marks an entity as an aggregate root that raises <see cref="IDomainEvent"/>s, or the type set by
/// <see cref="AggregateOptionsAttribute.DefaultDomainEventType"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class AggregateAttribute : Attribute;
