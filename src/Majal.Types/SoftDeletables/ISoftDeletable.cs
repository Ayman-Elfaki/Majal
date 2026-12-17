using System;

namespace Majal;

/// <summary>
/// An entity that is hidden instead of removed. A named global query filter excludes deleted rows, while history
/// (orders, reservations) keeps pointing at the original row.
/// </summary>
public interface ISoftDeletable
{
    /// <summary>
    /// Gets when the entity was deleted, or <see langword="null"/> while it is live.
    /// </summary>
    DateTimeOffset? DeletedAt { get; }

    /// <summary>
    /// Marks the entity deleted at <paramref name="now"/>. Deleting an entity that is already deleted keeps the
    /// original time.
    /// </summary>
    void Delete(DateTimeOffset now);

    /// <summary>
    /// Brings a deleted entity back.
    /// </summary>
    void Restore();
}
