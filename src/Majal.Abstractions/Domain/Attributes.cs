namespace Majal;

/// <summary>
/// An immutable consistency boundary: a <c>closed partial record</c> whose nested <see cref="StateAttribute"/> records are
/// the states it can be in, or a <c>sealed partial record</c> when it has no lifecycle.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class AggregateAttribute : Attribute;

/// <summary>One state of an aggregate, stored under <paramref name="name"/>. It has only the data and transitions valid in it.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class StateAttribute(string name) : Attribute
{
    /// <summary>The stored name. Renaming the type does not change it.</summary>
    public string Name { get; } = name;
}

/// <summary>A static method that starts an aggregate. Every one that others can call has to be marked.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class FactoryAttribute : Attribute;

/// <summary>A method that decides the next state of an aggregate, or refuses. Every one that others can call has to be marked.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class TransitionAttribute : Attribute;

/// <summary>
/// A parameterless method of an aggregate or one of its states that returns a <see cref="Refused"/> when the data does not
/// hold together, or <see langword="null"/>. It runs on every new state.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class InvariantAttribute : Attribute;

/// <summary>A typed identifier over a time-ordered <see cref="Guid"/>, on a <c>readonly partial record struct</c>.</summary>
[AttributeUsage(AttributeTargets.Struct)]
public sealed class IdAttribute : Attribute;

/// <summary>A validated value over one <typeparamref name="TValue"/>, on a <c>sealed partial record</c>.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ValueObjectAttribute<TValue> : Attribute;

/// <summary>A static method of a value object that cleans the raw value before its rules run (trimming, casing).</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class NormalizeAttribute : Attribute;

/// <summary>A static method of a value object that returns a <see cref="Refused"/> for a bad value, or <see langword="null"/>.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class RuleAttribute : Attribute;
