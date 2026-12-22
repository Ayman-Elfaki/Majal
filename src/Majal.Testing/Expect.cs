namespace Majal.Testing;

/// <summary>Something did not turn out as the test expected. Every test framework reports it as a failure.</summary>
public sealed class ExpectationException(string message, Exception? innerException = null) : Exception(message, innerException);

internal static class Expect
{
    /// <summary><c>Order.Paid</c> for a nested state, as it is written in code.</summary>
    public static string NameOf(Type type) => type.DeclaringType is { } outer ? $"{NameOf(outer)}.{type.Name}" : type.Name;

    public static void Events(IReadOnlyList<IDomainEvent> expected, IReadOnlyList<IDomainEvent> actual)
    {
        if (!expected.SequenceEqual(actual)) throw new ExpectationException($"Expected {List(expected)}, but it raised {List(actual)}.");
    }

    public static TEvent Event<TEvent>(IReadOnlyList<IDomainEvent> actual)
        where TEvent : IDomainEvent =>
        actual.OfType<TEvent>().ToList() is [var found] ? found : throw new ExpectationException($"Expected one {typeof(TEvent).Name}, but it raised {List(actual)}.");

    public static Refused Refusal(string code, Refused actual) =>
        actual.Code == code ? actual : throw new ExpectationException($"Expected the refusal {code}, but it was {Given.Describe(actual)}.");

    private static string List(IReadOnlyList<IDomainEvent> events) => events.Count == 0 ? "no event" : string.Join(", ", events);
}
