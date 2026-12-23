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

    /// <summary>
    /// Leaves aggregates in this state out of queries, like deleted ones. Only a <c>[Load]</c> of exactly this state, a
    /// repository and queries that say <c>IncludeHidden()</c> find them.
    /// </summary>
    public bool Hidden { get; set; }

    /// <summary>
    /// Says that a <see cref="WorkflowAttribute">workflow</see> may stay in this state for good, although it still handles
    /// events here, like money that arrives late. Any other state that something can still happen in needs a <see cref="TimeoutAttribute"/>.
    /// </summary>
    public bool Final { get; set; }
}

/// <summary>
/// A part of an aggregate with an identity of its own, on a <c>sealed partial record</c> whose data are its constructor
/// parameters. An aggregate holds them in an <see cref="EntityList{T}"/> or an <see cref="AppendOnly{T}"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class EntityAttribute : Attribute;

/// <summary>Stores who created and last changed the aggregate, and when. The columns are on its row, for queries.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class AuditableAttribute : Attribute;

/// <summary>
/// The property that says whom an aggregate belongs to, like a branch or a tenant. Queries and repositories only see what is
/// in the caller's <see cref="IScope{TKey}"/>. Without a value it belongs to all: everyone sees it, and only a caller who may
/// see everything can save it.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ScopeKeyAttribute : Attribute;

/// <summary>
/// Only one aggregate may have these values: on a state, only one that is in it, and on an aggregate, only one that is in a state
/// that is not hidden. The same properties on several states are one rule for all of them.
/// </summary>
/// <remarks>
/// It is a unique index, so it holds for requests at the same moment too. Whoever is second gets a conflict with the code
/// <c>{name}_exists</c>, and work in the background runs again. A value that is <see langword="null"/> can be there any number of times.
/// </remarks>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public sealed class UniqueAttribute(string property, params string[] others) : Attribute
{
    /// <summary>The names of the properties that are unique together.</summary>
    public IReadOnlyList<string> Properties { get; } = [property, .. others];
}

/// <summary>A static method that starts an aggregate. Every one that others can call has to be marked.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class FactoryAttribute : Attribute;

/// <summary>A method that decides the next state of an aggregate, or refuses. Every one that others can call has to be marked.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class TransitionAttribute : Attribute;

/// <summary>
/// A parameterless method of an aggregate, one of its states or an entity that returns a <see cref="Refused"/> when the data does not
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
