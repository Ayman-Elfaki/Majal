using System.Collections;
using System.Runtime.CompilerServices;

namespace Majal;

/// <summary>An immutable list that is equal to another with the same items in the same order.</summary>
[CollectionBuilder(typeof(ValueList), nameof(ValueList.Create))]
public sealed class ValueList<T> : IReadOnlyList<T>, IEquatable<ValueList<T>>
{
    private readonly T[] _items;

    internal ValueList(T[] items) => _items = items;

    public static ValueList<T> Empty { get; } = new([]);

    public int Count => _items.Length;

    public T this[int index] => _items[index];

    public ValueList<T> Add(T item) => new([.. _items, item]);

    public ValueList<T> SetItem(int index, T item)
    {
        var copy = (T[])_items.Clone();
        copy[index] = item;
        return new(copy);
    }

    public ValueList<T> RemoveAt(int index) => new([.. _items[..index], .. _items[(index + 1)..]]);

    public bool Equals(ValueList<T>? other) => other is not null && _items.AsSpan().SequenceEqual(other._items);

    public override bool Equals(object? obj) => Equals(obj as ValueList<T>);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in _items) hash.Add(item);
        return hash.ToHashCode();
    }

    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_items).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class ValueList
{
    public static ValueList<T> Create<T>(ReadOnlySpan<T> items) => new(items.ToArray());

    public static ValueList<T> From<T>(IEnumerable<T> items) => new([.. items]);
}

/// <summary>
/// An immutable list with at least one item. Removing may leave nothing, so <see cref="RemoveAt"/> returns
/// <see langword="null"/> then and the caller has to say what that means.
/// </summary>
/// <remarks>It has no collection expression, since <c>[]</c> would compile and then fail.</remarks>
public sealed class NonEmptyList<T> : IReadOnlyList<T>, IEquatable<NonEmptyList<T>>
{
    private readonly ValueList<T> _items;

    private NonEmptyList(ValueList<T> items) => _items = items;

    public int Count => _items.Count;

    public T this[int index] => _items[index];

    /// <summary>The list of <paramref name="items"/>, or <see langword="null"/> when there are none.</summary>
    public static NonEmptyList<T>? TryFrom(IEnumerable<T> items) =>
        ValueList.From(items) is { Count: > 0 } list ? new(list) : null;

    public NonEmptyList<T> Add(T item) => new(_items.Add(item));

    public NonEmptyList<T> SetItem(int index, T item) => new(_items.SetItem(index, item));

    public NonEmptyList<T>? RemoveAt(int index) => Count == 1 && index == 0 ? null : new(_items.RemoveAt(index));

    public bool Equals(NonEmptyList<T>? other) => other is not null && _items.Equals(other._items);

    public override bool Equals(object? obj) => Equals(obj as NonEmptyList<T>);

    public override int GetHashCode() => _items.GetHashCode();

    public IEnumerator<T> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class NonEmptyList
{
    public static NonEmptyList<T> Of<T>(T first, params ReadOnlySpan<T> rest) => NonEmptyList<T>.TryFrom([first, .. rest])!;
}
