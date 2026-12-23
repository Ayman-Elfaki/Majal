using System.ComponentModel;

namespace Majal;

/// <summary>An aggregate, whatever its identity is.</summary>
public interface IAggregate;

/// <summary>An aggregate with its identity and the version it was loaded at (0 until it is first saved).</summary>
public interface IAggregate<TId> : IAggregate
    where TId : notnull
{
    TId Id { get; }

    long Version { get; }

    /// <summary>Whether it is in a state that queries leave out.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    bool IsHidden => false;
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

/// <summary>A row that says who wrote it.</summary>
public interface IAuditedRow : IRow
{
    DateTimeOffset CreatedAt { get; }

    /// <summary>The id of the user who created it; <see langword="null"/> for the system itself.</summary>
    string? CreatedBy { get; }

    DateTimeOffset UpdatedAt { get; }

    string? UpdatedBy { get; }
}

/// <summary>Says which rows an aggregate is stored in, so that only a specification of those finds it.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IStoredAs<TRow>
    where TRow : class, IRow;

/// <summary>How an aggregate moves to and from its row. Generated for every <c>[Aggregate]</c>.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IAggregate<TSelf, TId, TRow> : IAggregate<TId>, IStoredAs<TRow>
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

    /// <summary>Whether it is a workflow with timeouts, so its row has a deadline.</summary>
    static virtual bool HasDeadline => false;

    /// <summary>How long it may stay in its state; <see langword="null"/> for as long as it likes.</summary>
    static virtual Wait? WaitOf(TSelf aggregate) => null;

    static virtual DateTimeOffset? DeadlineOf(TSelf aggregate) => null;

    static virtual TSelf WithDeadline(TSelf aggregate, DateTimeOffset? deadline) => aggregate;
}

/// <summary>
/// Receives the shape of a row, so persistence needs no reflection over domain types. The members do nothing by default, so
/// new ones can be added.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IRowShape
{
    /// <summary>A state, with the columns that must have a value in it and need not in another.</summary>
    void State(string name, params string[] requiredColumns)
    {
    }

    /// <summary>A state that queries leave out.</summary>
    void Hidden(string name)
    {
    }

    /// <summary>The column that says whom the row belongs to.</summary>
    void ScopeKey<TKey>(string property)
        where TKey : notnull
    {
    }

    /// <summary>Only one row in these states may have the values of these properties; in any state when none is given.</summary>
    void Unique(string[] properties, string[] states)
    {
    }

    /// <summary>The entities in a table of their own. <paramref name="isLoaded"/> is false for a history that only grows.</summary>
    void Entities<TEntity, TId, TRow>(string property, bool isLoaded)
        where TEntity : class, IEntity<TEntity, TId, TRow>
        where TId : notnull
        where TRow : class, IEntityRow<TId>
    {
    }

    /// <summary>A record with records or lists inside, or a list of those, stored as one JSON column.</summary>
    void Json<T>()
        where T : class
    {
    }

    void ValueObject<TSelf, TValue>()
        where TSelf : IValueObject<TSelf, TValue>
        where TValue : notnull
    {
    }

    /// <summary>A record made of several values, stored in columns of its own or inside a JSON list.</summary>
    void Composite<T>()
        where T : class
    {
    }

    /// <summary>A list of composite values, stored as one JSON column.</summary>
    void CompositeList<T>(string property)
        where T : class
    {
    }

    /// <summary>A list of value objects, stored as a list of their values.</summary>
    void ValueObjectList<TSelf, TValue>(string property)
        where TSelf : IValueObject<TSelf, TValue>
        where TValue : notnull
    {
    }
}

/// <summary>The stored row does not make up a valid state, for example a paid order without its payment.</summary>
public sealed class CorruptRowException(string aggregate, object id, string problem)
    : Exception($"The stored {aggregate} {id} is not valid: {problem}");
