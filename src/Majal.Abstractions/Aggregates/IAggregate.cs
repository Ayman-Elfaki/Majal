using System.Collections.Generic;

namespace Majal;

/// <summary>
/// The parts of an aggregate root the persistence layer needs on save, whatever its domain event type.
/// </summary>
public interface IAggregate
{
    /// <summary>
    /// Gets the optimistic concurrency token. It is a concurrency check, and the EF Core integration increments it
    /// whenever the aggregate is saved with changes.
    /// </summary>
    uint Version { get; }

    /// <summary>
    /// Returns whether a child of the aggregate changed since the last call (see the generated <c>Touch()</c>), and
    /// resets the marker. Used on save so that a change to a child also updates the root.
    /// </summary>
    bool ConsumeTouched();

    /// <summary>
    /// Checks the aggregate's invariants: the rules that must hold whenever it is saved, whichever methods changed it.
    /// Throws (usually a <see cref="DomainException"/>) when one is broken. The generated implementation calls the
    /// aggregate's <c>partial void EnsureInvariants()</c>, and does nothing when the aggregate doesn't implement it.
    /// The EF Core integration calls it on save for every added, modified or touched aggregate, after the domain event
    /// reactions and before anything is written.
    /// </summary>
    void EnsureInvariants();

    /// <summary>
    /// Increments <see cref="Version"/>. Called by the persistence layer when the aggregate is saved with changes.
    /// </summary>
    void IncrementVersion();

    /// <summary>
    /// Returns the pending domain events without reflecting over <see cref="IAggregate{TDomainEvent}"/>.
    /// </summary>
    IEnumerable<object> GetDomainEvents();
}

/// <summary>
/// A consistency boundary that raises domain events. The persistence layer collects them from tracked aggregates on
/// save, so the aggregate itself only raises them.
/// </summary>
public interface IAggregate<TDomainEvent> : IAggregate
{
    /// <summary>
    /// Gets the events raised since they were last dequeued.
    /// </summary>
    IReadOnlyCollection<TDomainEvent> DomainEvents { get; }

    /// <summary>
    /// Returns and clears the pending domain events.
    /// </summary>
    IReadOnlyList<TDomainEvent> DequeueDomainEvents();
}
