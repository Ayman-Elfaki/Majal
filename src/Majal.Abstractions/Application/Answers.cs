namespace Majal;

/// <summary>What a query answers when it can also refuse. No value at all is "not found".</summary>
public union Answer<T>(T, Refused, Invalid)
    where T : class;

/// <summary>
/// Asks for up to <paramref name="Size"/> rows after or before a cursor of another page. A request derives from it to take
/// these three as well, like <c>record Request(string? City = null) : PageRequest</c>.
/// </summary>
/// <param name="After">The <see cref="Page{T}.End"/> of the previous page.</param>
/// <param name="Before">The <see cref="Page{T}.Start"/> of the following page.</param>
public record PageRequest(string? After = null, string? Before = null, int Size = 20)
{
    public const int MaxSize = 200;
}

/// <summary>A page of rows in the order asked for, with the cursors of its two ends.</summary>
/// <param name="Start">Pass as <see cref="PageRequest.Before"/> for the previous page; <see langword="null"/> when there is none.</param>
/// <param name="End">Pass as <see cref="PageRequest.After"/> for the next page; <see langword="null"/> when there is none.</param>
public sealed record Page<T>(IReadOnlyList<T> Items, string? Start, string? End);
