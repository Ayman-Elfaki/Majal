namespace Majal.Testing;

/// <summary>How a feature answered. Every expectation that is not met throws an <see cref="ExpectationException"/>.</summary>
public sealed class Reply
{
    internal Reply(SliceResult result, IReadOnlyList<IDomainEvent> events) => (Result, Events) = (result, events);

    public SliceResult Result { get; }

    /// <summary>What the feature and the reactions to it raised. A refused feature changes nothing, so it has none.</summary>
    public IReadOnlyList<IDomainEvent> Events { get; }

    /// <summary>It did what it was asked to.</summary>
    public Reply Succeeded() => Result is Completed ? this : throw Unexpected("it to succeed");

    /// <summary>What it answered.</summary>
    public T Returned<T>()
        where T : class =>
        Result is Completed { Body: T body } ? body : throw Unexpected($"a {typeof(T).Name}");

    /// <summary>The id of what it created.</summary>
    public TId Created<TId>()
        where TId : struct => Returned<CreatedId<TId>>().Id;

    public Refused Refused(string code) => Result is Refused refused ? Expect.Refusal(code, refused) : throw Unexpected($"the refusal {code}");

    /// <summary>These fields of the request were wrong, each as its path and the code, like <c>lines empty</c>.</summary>
    public void Rejected(params IReadOnlyList<string> errors)
    {
        if (Result is not Rejected rejected || !Describe(rejected).SequenceEqual(errors)) throw Unexpected($"the errors {string.Join(", ", errors)}");
    }

    /// <summary>Nobody was signed in, and it needs somebody.</summary>
    public void NeedsSignIn()
    {
        if (Result is not Unauthenticated) throw Unexpected("it to need somebody who is signed in");
    }

    /// <summary>Exactly these events were raised, in this order.</summary>
    public Reply Raised(params IReadOnlyList<IDomainEvent> events)
    {
        Expect.Events(events, Succeeded().Events);
        return this;
    }

    /// <summary>The only event of this type that was raised.</summary>
    public TEvent Raised<TEvent>()
        where TEvent : IDomainEvent => Expect.Event<TEvent>(Succeeded().Events);

    private static IEnumerable<string> Describe(Rejected rejected) => rejected.Errors.Select(e => $"{e.Field} {e.Code}");

    private ExpectationException Unexpected(string expected) => new($"Expected {expected}, but " + (Result switch
    {
        Completed { Body: null } => "it answered nothing",
        Completed { Body: var body } => $"it answered {body}",
        Refused refused => $"it was refused: {Given.Describe(refused)}",
        Rejected rejected => $"the request had errors: {string.Join(", ", Describe(rejected))}",
        Unauthenticated => "nobody is signed in",
    }) + ".");
}
