namespace Majal;

#nullable enable

/// <summary>Maps <see cref="Outcome{T}"/>, <see cref="DomainError"/>, and <see cref="NotFoundError"/> to ASP.NET Core HTTP results.</summary>
public static class MajalOutcomeHttpExtensions
{
    /// <summary>
    /// Maps <paramref name="outcome"/> to HTTP <c>200 OK</c> with its value, or to a ProblemDetails response matching
    /// <see cref="MajalExceptionHandler"/>.
    /// </summary>
    public static global::Microsoft.AspNetCore.Http.IResult ToHttpResult<T>(this Outcome<T> outcome) =>
        outcome.Match(
            onValue: static value => global::Microsoft.AspNetCore.Http.Results.Ok(value),
            onDomainError: static error => error.ToHttpResult(),
            onNotFound: static error => error.ToHttpResult());

    /// <summary>
    /// Maps <paramref name="outcome"/> to the result of <paramref name="onSuccess"/> when it succeeded, or to a
    /// ProblemDetails response matching <see cref="MajalExceptionHandler"/>.
    /// </summary>
    public static global::Microsoft.AspNetCore.Http.IResult ToHttpResult<T>(
        this Outcome<T> outcome,
        global::System.Func<T, global::Microsoft.AspNetCore.Http.IResult> onSuccess)
    {
        if (onSuccess is null) throw new global::System.ArgumentNullException(nameof(onSuccess));

        return outcome.Match(
            onValue: onSuccess,
            onDomainError: static error => error.ToHttpResult(),
            onNotFound: static error => error.ToHttpResult());
    }

    /// <summary>Maps <paramref name="error"/> to a ProblemDetails response (Rule → 422, Conflict → 409, Forbidden → 403).</summary>
    public static global::Microsoft.AspNetCore.Http.IResult ToHttpResult(this DomainError error)
    {
        if (error is null) throw new global::System.ArgumentNullException(nameof(error));

        var status = error.Kind switch
        {
            DomainErrorKind.Conflict => global::Microsoft.AspNetCore.Http.StatusCodes.Status409Conflict,
            DomainErrorKind.Forbidden => global::Microsoft.AspNetCore.Http.StatusCodes.Status403Forbidden,
            _ => global::Microsoft.AspNetCore.Http.StatusCodes.Status422UnprocessableEntity,
        };

        var extensions = new global::System.Collections.Generic.Dictionary<string, object?>(2)
        {
            ["code"] = error.Code,
            ["details"] = error.Details,
        };

        return global::Microsoft.AspNetCore.Http.Results.Problem(
            title: error.Message,
            statusCode: status,
            extensions: extensions);
    }

    /// <summary>Maps <paramref name="error"/> to a 404 ProblemDetails response with <c>code: "not_found"</c>.</summary>
    public static global::Microsoft.AspNetCore.Http.IResult ToHttpResult(this NotFoundError error)
    {
        if (error is null) throw new global::System.ArgumentNullException(nameof(error));

        var extensions = new global::System.Collections.Generic.Dictionary<string, object?>(2)
        {
            ["code"] = "not_found",
            ["details"] = null,
        };

        return global::Microsoft.AspNetCore.Http.Results.Problem(
            title: $"{error.Resource} '{error.Key}' was not found.",
            statusCode: global::Microsoft.AspNetCore.Http.StatusCodes.Status404NotFound,
            extensions: extensions);
    }
}
