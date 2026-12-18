namespace Majal;

/// <summary>
/// Marker for events raised inside aggregates. Keep them plain, serializable records so that an outbox can persist
/// them before handlers run.
/// </summary>
public interface IDomainEvent;
