using System;
using System.Collections.Generic;
using System.Globalization;

namespace Majal;

/// <summary>
/// Who did something: a person or service by name, with their id when known, or the system itself (a background job, a
/// timer). Pass one to a <see cref="TimelineAttribute"/> entity's <c>Log</c>, so the timeline keeps the id beside the
/// name, and a renamed user still matches their entries.
/// </summary>
/// <typeparam name="TId">The type of the actor's id, such as <see cref="Guid"/>.</typeparam>
public sealed class Actor<TId> : IEquatable<Actor<TId>>
    where TId : struct, IEquatable<TId>
{
    private Actor(string name, TId? id, bool isSystem)
    {
        Name = name;
        Id = id;
        IsSystem = isSystem;
    }

    /// <summary>The system itself, named <c>system</c>.</summary>
    public static Actor<TId> System { get; } = new("system", null, true);

    /// <summary>Gets the display name.</summary>
    public string Name { get; }

    /// <summary>Gets the id, when the actor has one.</summary>
    public TId? Id { get; }

    /// <summary>Gets whether this is the system rather than a person or service.</summary>
    public bool IsSystem { get; }

    /// <summary>A person or service by <paramref name="name"/>, with their <paramref name="id"/> when known.</summary>
    /// <exception cref="DomainException">The name is empty (<c>required</c>).</exception>
    public static Actor<TId> Of(string name, TId? id = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("An actor needs a name.", "required");
        return new Actor<TId>(name.Trim(), id, false);
    }

    /// <summary>The system, under a name of its own such as <c>expiry-job</c>.</summary>
    public static Actor<TId> SystemAs(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("An actor needs a name.", "required");
        return new Actor<TId>(name.Trim(), null, true);
    }

    /// <summary>The id as text (invariant culture), as a <see cref="TimelineEntry"/> stores it.</summary>
    public string? IdText => Id is { } id ? Convert.ToString(id, CultureInfo.InvariantCulture) : null;

    /// <inheritdoc />
    public bool Equals(Actor<TId>? other) =>
        other is not null && Name == other.Name && IsSystem == other.IsSystem &&
        EqualityComparer<TId?>.Default.Equals(Id, other.Id);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as Actor<TId>);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        unchecked
        {
            var hash = Name.GetHashCode();
            hash = (hash * 397) ^ Id.GetHashCode();
            return (hash * 397) ^ IsSystem.GetHashCode();
        }
    }

    /// <inheritdoc />
    public override string ToString() => Id is null ? Name : $"{Name} ({IdText})";
}
