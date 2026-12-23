using System.Collections;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Majal;

/// <summary>A part of an aggregate with an identity of its own. Implemented by the generator for <c>[Entity]</c> records.</summary>
public interface IEntity
{
    [EditorBrowsable(EditorBrowsableState.Never)]
    object Key { get; }

    /// <summary>Its first broken invariant. The aggregate asks for it on every new state.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    Refused? Check() => null;
}

public interface IEntity<TId> : IEntity
    where TId : notnull
{
    TId Id { get; }

    object IEntity.Key => Id;
}

/// <summary>How an entity moves to and from its row. Generated for every <c>[Entity]</c>.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IEntity<TSelf, TId, TRow> : IEntity<TId>
    where TSelf : class, IEntity<TSelf, TId, TRow>
    where TId : notnull
    where TRow : class, IEntityRow<TId>
{
    static abstract void Describe(IRowShape shape);

    static abstract TRow NewRow();

    static abstract void Write(TSelf entity, TRow row, long position);

    static abstract TSelf Read(TRow row);
}

/// <summary>The stored form of an entity: read it freely, but only generated code can write it.</summary>
public interface IEntityRow<TId>
    where TId : notnull
{
    TId Id { get; }

    /// <summary>Orders the entities of its aggregate: a list as it is, a history as its entries were added. Only the order means something.</summary>
    long Position { get; }
}

/// <summary>The entities of an aggregate: an immutable, ordered list in which every id is there once.</summary>
[CollectionBuilder(typeof(EntityList), nameof(EntityList.Create))]
public sealed class EntityList<T> : IReadOnlyList<T>, IEquatable<EntityList<T>>
    where T : class, IEntity
{
    private readonly ValueList<T> _items;

    internal EntityList(ValueList<T> items)
    {
        if (items.Select(i => i.Key).Distinct().Count() < items.Count) throw new ArgumentException($"A {typeof(T).Name} is in the list twice.", nameof(items));
        _items = items;
    }

    public static EntityList<T> Empty { get; } = new(ValueList<T>.Empty);

    public int Count => _items.Count;

    public T this[int index] => _items[index];

    /// <summary>Adds an entity that is not there yet. Use <see cref="Put"/> when it may be.</summary>
    /// <exception cref="ArgumentException">One with its id is already there.</exception>
    public EntityList<T> Add(T item) => new(_items.Add(item));

    /// <summary>Replaces the entity with the same id in its place, or adds it at the end.</summary>
    public EntityList<T> Put(T item)
    {
        var index = IndexOf(item.Key);
        return new(index < 0 ? _items.Add(item) : _items.SetItem(index, item));
    }

    internal T? Find(object key) => IndexOf(key) is var index and >= 0 ? _items[index] : null;

    internal EntityList<T> Remove(object key) => IndexOf(key) is var index and >= 0 ? new(_items.RemoveAt(index)) : this;

    private int IndexOf(object key)
    {
        for (var i = 0; i < _items.Count; i++)
        {
            if (_items[i].Key.Equals(key)) return i;
        }

        return -1;
    }

    public bool Equals(EntityList<T>? other) => other is not null && _items.Equals(other._items);

    public override bool Equals(object? obj) => Equals(obj as EntityList<T>);

    public override int GetHashCode() => _items.GetHashCode();

    public IEnumerator<T> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class EntityList
{
    public static EntityList<T> Create<T>(ReadOnlySpan<T> items)
        where T : class, IEntity =>
        new(ValueList.Create(items));

    public static EntityList<T> From<T>(IEnumerable<T> items)
        where T : class, IEntity =>
        new(ValueList.From(items));

    /// <summary>The entity with this id, or <see langword="null"/>. An id of another type does not compile.</summary>
    public static T? Find<T, TId>(this EntityList<T> entities, TId id)
        where T : class, IEntity<TId>
        where TId : notnull =>
        entities.Find((object)id);

    /// <summary>The list without the entity with this id.</summary>
    public static EntityList<T> Remove<T, TId>(this EntityList<T> entities, TId id)
        where T : class, IEntity<TId>
        where TId : notnull =>
        entities.Remove((object)id);
}

/// <summary>
/// The history of an aggregate, which only grows: entries are added and stored, but never loaded again, changed or removed.
/// It holds just the new entries, so there is nothing to read here; query the rows for the rest.
/// </summary>
public sealed class AppendOnly<T>
    where T : class, IEntity
{
    private AppendOnly(EntityList<T> added) => Added = added;

    /// <summary>No new entries.</summary>
    public static AppendOnly<T> None { get; } = new(EntityList<T>.Empty);

    internal EntityList<T> Added { get; }

    public AppendOnly<T> Add(T entry) => new(Added.Add(entry));
}

/// <summary>Moves entities to and from the rows below an aggregate's row.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class EntityRows
{
    /// <summary>More entries than a history gets in one commit.</summary>
    private const long MaxEntries = 1_000_000;

    /// <summary>Makes the rows those of <paramref name="entities"/>, keeping the row of every entity that stays.</summary>
    public static void Write<TEntity, TId, TRow>(List<TRow> rows, EntityList<TEntity>? entities)
        where TEntity : class, IEntity<TEntity, TId, TRow>
        where TId : notnull
        where TRow : class, IEntityRow<TId>
    {
        entities ??= EntityList<TEntity>.Empty;
        rows.RemoveAll(row => entities.Find(row.Id) is null);
        Write<TEntity, TId, TRow>(rows, entities, first: 0);
    }

    /// <summary>Adds rows for the new entries.</summary>
    /// <param name="version">
    /// The version they are saved with. The entries before are not loaded, so it is what puts these after them.
    /// </param>
    public static void Append<TEntity, TId, TRow>(List<TRow> rows, AppendOnly<TEntity> entries, long version)
        where TEntity : class, IEntity<TEntity, TId, TRow>
        where TId : notnull
        where TRow : class, IEntityRow<TId> =>
        Write<TEntity, TId, TRow>(rows, entries.Added, first: version * MaxEntries + rows.Count);

    public static EntityList<TEntity> Read<TEntity, TId, TRow>(List<TRow> rows)
        where TEntity : class, IEntity<TEntity, TId, TRow>
        where TId : notnull
        where TRow : class, IEntityRow<TId> =>
        EntityList.From(rows.OrderBy(row => row.Position).Select(TEntity.Read));

    /// <summary>The first broken invariant among the entities.</summary>
    public static Refused? Check(IEnumerable<IEntity> entities) => entities.Select(entity => entity.Check()).FirstOrDefault(refusal => refusal is not null);

    public static Refused? Check<TEntity>(AppendOnly<TEntity> entries)
        where TEntity : class, IEntity =>
        Check(entries.Added);

    private static void Write<TEntity, TId, TRow>(List<TRow> rows, EntityList<TEntity> entities, long first)
        where TEntity : class, IEntity<TEntity, TId, TRow>
        where TId : notnull
        where TRow : class, IEntityRow<TId>
    {
        var existing = rows.ToDictionary(row => row.Id);
        for (var i = 0; i < entities.Count; i++)
        {
            var isNew = !existing.TryGetValue(entities[i].Id, out var row);
            row ??= TEntity.NewRow();
            // An entry of a history keeps the place it got first, also when its aggregate is written twice.
            TEntity.Write(entities[i], row, first == 0 || isNew ? first + i : row.Position);
            if (isNew) rows.Add(row);
        }
    }
}
