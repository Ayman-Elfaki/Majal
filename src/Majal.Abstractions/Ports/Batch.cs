using System.Collections;

namespace Majal;

/// <summary>
/// The first of those that match, and whether there are more: what a job takes to deal with all of them in turns.
/// </summary>
public sealed class Batch<T>(IReadOnlyList<T> items, bool hasMore) : IReadOnlyList<T>
{
    /// <summary>Whether the limit left some out.</summary>
    public bool HasMore { get; } = hasMore;

    public int Count => items.Count;

    public T this[int index] => items[index];

    public IEnumerator<T> GetEnumerator() => items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
