namespace Majal.Testing;

/// <summary>A test of an aggregate by itself: no database, no services, only decisions.</summary>
/// <example>
/// <code>
/// Given.That(Order.Place(address, lines))
///     .When(order => order.Pay(payment, order.Total, now))
///     .Raised(new OrderPaid(...))
///     .Became&lt;Order.Paid&gt;();
/// </code>
/// </example>
public static class Given
{
    /// <summary>What was decided before the test begins. Its events are history.</summary>
    /// <exception cref="ExpectationException">The decision is a refusal.</exception>
    public static Given<T> That<T>(Decision<T> decision)
        where T : class =>
        That(Accept(decision));

    public static Given<T> That<T>(T state)
        where T : class => new(state);

    /// <summary>Runs a factory, for which there is nothing to be given.</summary>
    public static Decided<T> When<T>(Func<Decision<T>> act)
        where T : class => new(act());

    internal static T Accept<T>(Decision<T> decision)
        where T : class =>
        decision.IsAccepted(out var state, out var refusal) ? state : throw new ExpectationException($"What is given was refused: {Describe(refusal)}.");

    internal static string Describe(Refused refused) => $"{refused.Code} ({refused.Message})";
}

/// <summary>An aggregate as it is when the test begins.</summary>
public sealed class Given<T>
    where T : class
{
    internal Given(T state) => State = state;

    public T State { get; }

    /// <summary>Goes on to another state before the test begins.</summary>
    /// <exception cref="ExpectationException">The decision is a refusal.</exception>
    public Given<TNext> And<TNext>(Func<T, Decision<TNext>> act)
        where TNext : class => Given.That(act(State));

    public Decided<TNext> When<TNext>(Func<T, Decision<TNext>> act)
        where TNext : class => new(act(State));
}

/// <summary>What an aggregate decided. Every expectation that is not met throws an <see cref="ExpectationException"/>.</summary>
public sealed class Decided<T>
    where T : class
{
    internal Decided(Decision<T> decision) => Decision = decision;

    public Decision<T> Decision { get; }

    /// <summary>The state it led to.</summary>
    public T State => Accepted().State;

    /// <summary>The state it led to, when the decision itself leaves open which.</summary>
    public TState Became<TState>()
        where TState : class, T =>
        State as TState ?? throw new ExpectationException($"Expected {Expect.NameOf(typeof(TState))}, but it became {Expect.NameOf(State.GetType())}.");

    /// <summary>It raised exactly these events, in this order.</summary>
    public Decided<T> Raised(params IReadOnlyList<IDomainEvent> events)
    {
        Expect.Events(events, Accepted().Events);
        return this;
    }

    /// <summary>The only event of this type that it raised.</summary>
    public TEvent Raised<TEvent>()
        where TEvent : IDomainEvent => Expect.Event<TEvent>(Accepted().Events);

    public Refused Refused(string code) => Decision.IsAccepted(out var state, out var refusal)
        ? throw new ExpectationException($"Expected the refusal {code}, but it became {Expect.NameOf(state.GetType())}.")
        : Expect.Refusal(code, refusal);

    private Accepted<T> Accepted() => Decision switch
    {
        Accepted<T> accepted => accepted,
        Refused refused => throw new ExpectationException($"Expected it to be accepted, but it was refused: {Given.Describe(refused)}."),
    };
}
