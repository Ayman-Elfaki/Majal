using System;

namespace Majal;

/// <summary>
/// Creation and modification timestamps maintained by the persistence layer, never by callers.
/// </summary>
public interface IAuditable
{
    /// <summary>
    /// Gets when the entity was first saved.
    /// </summary>
    DateTimeOffset CreatedAt { get; }

    /// <summary>
    /// Gets when the entity was last saved. Equal to <see cref="CreatedAt"/> until the first update.
    /// </summary>
    DateTimeOffset UpdatedAt { get; }

    /// <summary>
    /// Sets both timestamps to <paramref name="now"/>. Called when the entity is first saved.
    /// </summary>
    void StampCreated(DateTimeOffset now);

    /// <summary>
    /// Sets <see cref="UpdatedAt"/> to <paramref name="now"/>. Called when a change to the entity is saved.
    /// </summary>
    void StampUpdated(DateTimeOffset now);
}
