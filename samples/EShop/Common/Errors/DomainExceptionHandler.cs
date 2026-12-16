using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace EShop.Common.Errors;

/// <summary>
/// Turns Majal's domain exceptions into problem details: <see cref="NotFoundException"/> is a 404,
/// <see cref="ConflictException"/> a 409, <see cref="ForbiddenException"/> (such as a <see cref="ScopeViolationException"/>) a 403,
/// and any other <see cref="DomainException"/> a 422 that carries its code. A stale version and a unique-index clash are 409s too.
/// </summary>
public sealed class DomainExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    // SQLITE_CONSTRAINT_UNIQUE
    private const int UniqueConstraintFailed = 2067;

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken ct)
    {
        var (status, code) = exception switch
        {
            NotFoundException => (StatusCodes.Status404NotFound, "not_found"),
            ConflictException conflict => (StatusCodes.Status409Conflict, conflict.Code),
            ForbiddenException forbidden => (StatusCodes.Status403Forbidden, forbidden.Code),
            DomainException rule => (StatusCodes.Status422UnprocessableEntity, rule.Code),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "concurrency"),
            DbUpdateException { InnerException: SqliteException { SqliteExtendedErrorCode: UniqueConstraintFailed } } =>
                (StatusCodes.Status409Conflict, "duplicate"),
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
