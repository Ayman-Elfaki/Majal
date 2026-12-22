namespace Majal;

/// <summary>A slice that ran. <paramref name="Body"/> is <see langword="null"/> when there is nothing to answer.</summary>
public sealed record Completed(object? Body, bool Created = false);

/// <summary>A request with missing or wrong fields; nothing ran.</summary>
public sealed record Rejected(IReadOnlyList<Invalid> Errors);

/// <summary>Nobody is signed in, and the slice needs somebody.</summary>
public sealed record Unauthenticated
{
    public static Unauthenticated Instance { get; } = new();
}

/// <summary>How a slice ended.</summary>
public union SliceResult(Completed, Refused, Rejected, Unauthenticated);

/// <summary>The body of the answer to a request that created an aggregate.</summary>
public sealed record CreatedId<TId>(TId Id);
