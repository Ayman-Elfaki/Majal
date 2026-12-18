using System;

namespace Majal;

/// <summary>
/// Marks an entity whose data is cached. With EF Core, Majal collects the tags of every added, modified or deleted
/// cached entity on save and hands them to the registered <see cref="ICacheInvalidator"/> once the changes are
/// committed: right after the save, or when an explicit transaction commits.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class CachedAttribute : Attribute
{
    /// <summary>Marks the entity as cached under <paramref name="tags"/>, or under its type name when none are given.</summary>
    /// <param name="tags">The cache tags to invalidate when the entity changes, such as <c>"catalog"</c>.</param>
    public CachedAttribute(params string[] tags) => Tags = tags ?? [];

    /// <summary>Gets the cache tags to invalidate. Empty means the entity's type name.</summary>
    public string[] Tags { get; }
}
