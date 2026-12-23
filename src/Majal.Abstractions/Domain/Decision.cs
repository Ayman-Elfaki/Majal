using System.Diagnostics.CodeAnalysis;

namespace Majal;

/// <summary>Something that happened to an aggregate.</summary>
public interface IDomainEvent;

/// <summary>Why a decision was refused; the edge of the application turns it into its own kind of answer.</summary>
public enum RefusalKind
{
    /// <summary>A business rule does not allow it.</summary>
    Rule,

    /// <summary>The current state, or a concurrent change, does not allow it.</summary>
    Conflict,

    /// <summary>What it is about does not exist.</summary>
    NotFound,

    /// <summary>The caller may not do it.</summary>
    Forbidden,
}

/// <summary>A decision that was not taken, with a stable code that clients translate.</summary>
public sealed record Refused(string Code, string Message, RefusalKind Kind = RefusalKind.Rule);

/// <summary>A decision that was taken: the new state and what happened on the way to it.</summary>
public sealed record Accepted<T>(T State, IReadOnlyList<IDomainEvent> Events)
    where T : class;

/// <summary>What a factory or a transition returns: the next state with its events, or a refusal.</summary>
public union Decision<T>(Accepted<T>, Refused)
    where T : class
{
    /// <summary>Adds an event to an accepted decision; a refusal stays as it is.</summary>
    public Decision<T> Raise(IDomainEvent domainEvent) => this switch
    {
        Accepted<T> accepted => accepted with { Events = [.. accepted.Events, domainEvent] },
        Refused refused => refused,
    };

    /// <summary>Adds an event built from the new state.</summary>
    public Decision<T> Raise(Func<T, IDomainEvent> domainEvent) => this switch
    {
        Accepted<T> accepted => accepted with { Events = [.. accepted.Events, domainEvent(accepted.State)] },
        Refused refused => refused,
    };

    /// <summary>Takes the next decision on the new state, keeping the events of both.</summary>
    public Decision<TNext> Then<TNext>(Func<T, Decision<TNext>> next)
        where TNext : class
    {
        switch (this)
        {
            case Refused refused:
                return refused;
            case Accepted<T> accepted:
                return next(accepted.State) switch
                {
                    Accepted<TNext> following => following with { Events = [.. accepted.Events, .. following.Events] },
                    Refused refused => refused,
                };
            default:
                throw new InvalidOperationException("The decision was never taken.");
        }
    }

    /// <summary>The new state, or the refusal.</summary>
    public bool IsAccepted([NotNullWhen(true)] out T? state, [NotNullWhen(false)] out Refused? refusal)
    {
        (state, refusal) = this switch
        {
            Accepted<T> accepted => (accepted.State, (Refused?)null),
            Refused refused => ((T?)null, refused),
        };
        return refusal is null;
    }

    /// <summary>Why it was refused; <see langword="null"/> when it was accepted.</summary>
    public Refused? Refusal => IsAccepted(out _, out var refusal) ? null : refusal;

    /// <summary>The new state; throws when refused. For tests and seed data, where a refusal is a bug.</summary>
    public T StateOrThrow() => IsAccepted(out var state, out var refusal)
        ? state
        : throw new InvalidOperationException($"Refused ({refusal.Code}): {refusal.Message}");
}
