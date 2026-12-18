using System;

namespace Majal;

/// <summary>
/// Registers the decorated class with a <c>Scoped</c> lifetime as itself in dependency injection.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class ScopedAttribute : Attribute
{
    /// <summary>Gets or sets an optional service key for keyed dependency injection registration.</summary>
    public object? Key { get; set; }
}

/// <summary>
/// Registers the decorated class with a <c>Scoped</c> lifetime as <typeparamref name="TService"/> in dependency injection.
/// When combined with <see cref="ScopedAttribute"/> (unkeyed) on the same class, callers resolving either type share the
/// same scoped instance.
/// </summary>
/// <typeparam name="TService">The service contract implemented or inherited by the decorated class.</typeparam>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class ScopedAttribute<TService> : Attribute
{
    /// <summary>Gets or sets an optional service key for keyed dependency injection registration.</summary>
    public object? Key { get; set; }
}

/// <summary>
/// Registers the decorated class with a <c>Singleton</c> lifetime as itself in dependency injection.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class SingletonAttribute : Attribute
{
    /// <summary>Gets or sets an optional service key for keyed dependency injection registration.</summary>
    public object? Key { get; set; }
}

/// <summary>
/// Registers the decorated class with a <c>Singleton</c> lifetime as <typeparamref name="TService"/> in dependency injection.
/// When combined with <see cref="SingletonAttribute"/> (unkeyed) on the same class, callers resolving either type share the
/// same singleton instance.
/// </summary>
/// <typeparam name="TService">The service contract implemented or inherited by the decorated class.</typeparam>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class SingletonAttribute<TService> : Attribute
{
    /// <summary>Gets or sets an optional service key for keyed dependency injection registration.</summary>
    public object? Key { get; set; }
}

/// <summary>
/// Registers the decorated class with a <c>Transient</c> lifetime as itself in dependency injection.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class TransientAttribute : Attribute
{
    /// <summary>Gets or sets an optional service key for keyed dependency injection registration.</summary>
    public object? Key { get; set; }
}

/// <summary>
/// Registers the decorated class with a <c>Transient</c> lifetime as <typeparamref name="TService"/> in dependency injection.
/// </summary>
/// <typeparam name="TService">The service contract implemented or inherited by the decorated class.</typeparam>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class TransientAttribute<TService> : Attribute
{
    /// <summary>Gets or sets an optional service key for keyed dependency injection registration.</summary>
    public object? Key { get; set; }
}
