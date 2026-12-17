using System;

namespace Majal;

/// <summary>
/// Configures Aggregate generator defaults at the assembly level.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class AggregateOptionsAttribute : Attribute
{
    /// <summary>
    /// The default domain event type for aggregates that use the non-generic [Aggregate] attribute.
    /// When set, [Aggregate] uses this type instead of <see cref="IDomainEvent"/>.
    /// </summary>
    public Type? DefaultDomainEventType { get; set; }
}
