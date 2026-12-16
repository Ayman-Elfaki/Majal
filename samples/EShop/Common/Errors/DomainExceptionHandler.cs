using Microsoft.AspNetCore.Diagnostics;

namespace EShop.Common.Errors;

/// <summary>
/// Turns Majal's domain exceptions into problem details: <see cref="NotFoundException"/> is a 404,
/// <see cref="ConflictException"/> a 409, <see cref="ScopeViolationException"/> a 403, and any other <see cref="DomainException"/> a 422 that carries its code.
/// </summary>
public sealed class DomainExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken ct)
    {
        var (status, code) = exception switch
        {
            NotFoundException => (StatusCodes.Status404NotFound, "not_found"),
            ConflictException conflict => (StatusCodes.Status409Conflict, conflict.Code),
            ScopeViolationException outside => (StatusCodes.Status403Forbidden, outside.Code),
            DomainException rule => (StatusCodes.Status422UnprocessableEntity, rule.Code),
            _ => (0, null),
        };
        if (status == 0) return false;

        httpContext.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails =
            {
                Status = status,
                Title = exception.Message,
                Extensions = { ["code"] = code, ["details"] = (exception as DomainException)?.Details },
            },
        });
    }
}
