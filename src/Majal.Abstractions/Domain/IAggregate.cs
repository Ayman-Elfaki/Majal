using System.ComponentModel;

namespace Majal;

/// <summary>An aggregate with its identity and the version it was loaded at (0 until it is first saved).</summary>
public interface IAggregate<TId>
    where TId : notnull
{
    TId Id { get; }

    long Version { get; }
}

/// <summary>
/// Marks which load or save a snapshot descends from. Every copy made with <c>with</c> or by a transition carries it, so a
/// repository can tell a successor of its current snapshot from a stale one.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class Lineage;

/// <summary>The stored form of an aggregate: read it freely, but only generated code can write it.</summary>
public interface IRow
{
    /// <summary>The stored name of the aggregate's state.</summary>
    string State { get; }

    long Version { get; }
}

/// <summary>How an aggregate moves to and from its row. Generated for every <c>[Aggregate]</c>.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IAggregate<TSelf, TId, TRow> : IAggregate<TId>
    where TSelf : class, IAggregate<TSelf, TId, TRow>
    where TId : notnull
    where TRow : class, IRow
{
    /// <summary>The aggregate's name in error codes and tables, like <c>order</c>.</summary>
    static abstract string Name { get; }

    static abstract void Describe(IRowShape shape);

    static abstract TRow NewRow();

    static abstract void Write(TSelf aggregate, TRow row, long version);

    static abstract TSelf Read(TRow row, Lineage lineage);

    static abstract Lineage? LineageOf(TSelf aggregate);

    static abstract TSelf Continue(TSelf aggregate, long version, Lineage lineage);
}

/// <summary>Receives the shape of a row, so persistence needs no reflection over domain types.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IRowShape
{
    /// <summary>A state, with the columns that must have a value in it and need not in another.</summary>
    void State(string name, params string[] requiredColumns);

    void ValueObject<TSelf, TValue>()
        where TSelf : IValueObject<TSelf, TValue>
        where TValue : notnull;

    /// <summary>A record made of several values, stored in columns of its own or inside a JSON list.</summary>
    void Composite<T>()
        where T : class;

    /// <summary>A list of composite values, stored as one JSON column.</summary>
    void CompositeList<T>(string property)
        where T : class;

    /// <summary>A list of value objects, stored as a list of their values.</summary>
    void ValueObjectList<TSelf, TValue>(string property)
        where TSelf : IValueObject<TSelf, TValue>
        where TValue : notnull;
}

/// <summary>The stored row does not make up a valid state, for example a paid order without its payment.</summary>
public sealed class CorruptRowException(string aggregate, object id, string problem)
    : Exception($"The stored {aggregate} {id} is not valid: {problem}");
