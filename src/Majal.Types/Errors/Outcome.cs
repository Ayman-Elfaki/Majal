#if NET11_0_OR_GREATER
using System;
using System.Threading.Tasks;

namespace Majal;

/// <summary>Which of Majal's exceptions a <see cref="DomainError"/> stands for.</summary>
public enum DomainErrorKind
{
    /// <summary>A broken business rule: <see cref="DomainException"/>, usually HTTP 422.</summary>
    Rule,

    /// <summary>A conflict with the current state: <see cref="ConflictException"/>, usually HTTP 409.</summary>
    Conflict,

    /// <summary>An operation the caller may not perform: <see cref="ForbiddenException"/>, usually HTTP 403.</summary>
    Forbidden,
}

/// <summary>A broken rule as a value: what a <see cref="DomainException"/> carries, for an <see cref="Outcome{T}"/>.</summary>
/// <param name="Code">The stable, machine-readable code that front ends can translate.</param>
/// <param name="Message">What went wrong, for logs and developers.</param>
/// <param name="Kind">Which exception it stands for.</param>
public sealed record DomainError(string Code, string Message, DomainErrorKind Kind = DomainErrorKind.Rule)
{
    /// <summary>Gets what front ends need to explain the violation, as <see cref="DomainException.Details"/>.</summary>
    public object? Details { get; init; }

    /// <summary>The error a <see cref="DomainException"/> (or a <see cref="ConflictException"/> or <see cref="ForbiddenException"/>) describes.</summary>
    public static DomainError From(DomainException exception)
    {
        if (exception is null) throw new ArgumentNullException(nameof(exception));

        var kind = exception switch
        {
            ConflictException => DomainErrorKind.Conflict,
            ForbiddenException => DomainErrorKind.Forbidden,
            _ => DomainErrorKind.Rule,
        };
        return new DomainError(exception.Code, exception.Message, kind) { Details = exception.Details };
    }

    /// <summary>The exception this error stands for, to throw where a caller expects one.</summary>
    public DomainException ToException() => Kind switch
    {
        DomainErrorKind.Conflict => new ConflictException(Message, Code) { Details = Details },
        DomainErrorKind.Forbidden => new ForbiddenException(Message, Code) { Details = Details },
        _ => new DomainException(Message, Code) { Details = Details },
    };
}

/// <summary>A missing resource as a value: what a <see cref="NotFoundException"/> carries, for an <see cref="Outcome{T}"/>.</summary>
/// <param name="Resource">The name of the missing resource, such as the entity type.</param>
/// <param name="Key">The key that was looked up.</param>
public sealed record NotFoundError(string Resource, object Key)
{
    /// <summary>The error for entity type <typeparamref name="T"/>.</summary>
    public static NotFoundError For<T>(object key) => new(typeof(T).Name, key);

    /// <summary>The exception this error stands for, to throw where a caller expects one.</summary>
    public NotFoundException ToException() => new(Resource, Key);
}

/// <summary>
/// A C# 15 union of a result and the reasons there is none: the <typeparamref name="T"/> asked for, a
/// <see cref="DomainError"/> or a <see cref="NotFoundError"/>. It is Majal's errors as values, beside the exceptions
/// rather than instead of them: <see cref="Outcome.Try{T}(Func{T})"/> turns the exceptions into an outcome, and
/// <see cref="GetValueOrThrow"/> turns an outcome back into them. A <c>switch</c> over it must name every case:
/// <code>
/// return await db.Orders.TryGetAsync(id, ct) switch
/// {
///     Order order => Results.Ok(OrderDto.FromEntity(order)),
///     NotFoundError missing => Results.NotFound(missing.Key),
///     DomainError error => Results.UnprocessableEntity(error.Code),
///     null => throw new UnreachableException(),
/// };
/// </code>
/// </summary>
/// <typeparam name="T">The result's type.</typeparam>
public union Outcome<T>(T, DomainError, NotFoundError)
{
    /// <summary>Whether it holds a <typeparamref name="T"/>.</summary>
    public bool Succeeded => Value is T;

    /// <summary>The <typeparamref name="T"/> it holds; otherwise throws the exception its error stands for.</summary>
    /// <exception cref="DomainException">It holds a <see cref="DomainError"/>.</exception>
    /// <exception cref="NotFoundException">It holds a <see cref="NotFoundError"/>.</exception>
    /// <exception cref="InvalidOperationException">It holds nothing (a default outcome).</exception>
    public T GetValueOrThrow() => Value switch
    {
        T value => value,
        DomainError error => throw error.ToException(),
        NotFoundError missing => throw missing.ToException(),
        _ => throw new InvalidOperationException($"The {nameof(Outcome<T>)}<{typeof(T).Name}> holds nothing."),
    };
}

/// <summary>Turns Majal's exceptions into an <see cref="Outcome{T}"/>.</summary>
public static class Outcome
{
    /// <summary>
    /// Runs <paramref name="action"/> and returns its result, or the <see cref="DomainError"/> or
    /// <see cref="NotFoundError"/> it threw (a <see cref="DomainException"/> and its subclasses, a
    /// <see cref="NotFoundException"/>). Any other exception propagates.
    /// </summary>
    public static Outcome<T> Try<T>(Func<T> action)
    {
        if (action is null) throw new ArgumentNullException(nameof(action));

        try
        {
            return new Outcome<T>(action());
        }
        catch (DomainException exception)
        {
            return DomainError.From(exception);
        }
        catch (NotFoundException exception)
        {
            return new NotFoundError(exception.Resource, exception.Key);
        }
    }

    /// <summary>The asynchronous <see cref="Try{T}(Func{T})"/>.</summary>
    public static async Task<Outcome<T>> TryAsync<T>(Func<Task<T>> action)
    {
        if (action is null) throw new ArgumentNullException(nameof(action));

        try
        {
            return new Outcome<T>(await action().ConfigureAwait(false));
        }
        catch (DomainException exception)
        {
            return DomainError.From(exception);
        }
        catch (NotFoundException exception)
        {
            return new NotFoundError(exception.Resource, exception.Key);
        }
    }
}
#endif
