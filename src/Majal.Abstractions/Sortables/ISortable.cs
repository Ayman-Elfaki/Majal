namespace Majal;

/// <summary>
/// An entity that users can reorder, for example by drag and drop.
/// </summary>
public interface ISortable
{
    /// <summary>
    /// Gets the zero-based position of the entity among its siblings.
    /// </summary>
    int SortOrder { get; }

    /// <summary>
    /// Moves the entity to <paramref name="sortOrder"/>.
    /// </summary>
    void MoveTo(int sortOrder);
}
