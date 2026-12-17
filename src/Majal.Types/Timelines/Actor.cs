using System;
using System.Globalization;

namespace Majal;

/// <summary>
/// Who did something: a person or service by name, with their id when known, or the system itself (a background job, a
/// timer). Pass one to a <see cref="TimelineAttribute"/> entity's <c>Log</c>, so the timeline keeps the id beside the
/// name, and a renamed user still matches their entries.
/// </summary>
public sealed class Actor : IEquatable<Actor>
{
    private Actor(string name, string? id, bool isSystem)
    {
        Name = name;
        Id = id;
        IsSystem = isSystem;
    }

    /// <summary>The system itself, named <c>system</c>.</summary>
    public static Actor System { get; } = new("system", null, true);

    /// <summary>Gets the display name.</summary>
    public string Name { get; }

    /// <summary>Gets the id, when the actor has one.</summary>
    public string? Id { get; }

    /// <summary>Gets whether this is the system rather than a person or service.</summary>
    public bool IsSystem { get; }

    /// <summary>A person or service by <paramref name="name"/>, with their <paramref name="id"/> when known.</summary>
    /// <exception cref="DomainException">The name is empty (<c>required</c>).</exception>
    public static Actor Of(string name, string? id = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("An actor needs a name.", "required");
        var normalizedId = string.IsNullOrWhiteSpace(id) ? null : id!.Trim();
        return new Actor(name.Trim(), normalizedId, false);
    }

    /// <summary>A person or service by <paramref name="name"/>, with their value-type <paramref name="id"/> formatted with invariant culture.</summary>
    /// <exception cref="DomainException">The name is empty (<c>required</c>).</exception>
    public static Actor Of<TId>(string name, TId id)
        where TId : struct
        => Of(name, Convert.ToString(id, CultureInfo.InvariantCulture));

    /// <summary>The system, under a name of its own such as <c>expiry-job</c>.</summary>
    public static Actor SystemAs(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("An actor needs a name.", "required");
        return new Actor(name.Trim(), null, true);
    }

    /// <inheritdoc />
    public bool Equals(Actor? other) =>
        other is not null && Name == other.Name && Id == other.Id && IsSystem == other.IsSystem;

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as Actor);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        unchecked
        {
            var hash = Name.GetHashCode();
            hash = (hash * 397) ^ (Id?.GetHashCode() ?? 0);
            return (hash * 397) ^ IsSystem.GetHashCode();
        }
    }

    /// <inheritdoc />
    public override string ToString() => Id is null ? Name : $"{Name} ({Id})";
}
