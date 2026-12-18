namespace Majal;

#nullable enable

/// <summary>Describes the RFC 7807 problem-details response written by <see cref="MajalExceptionHandler"/>.</summary>
/// <param name="Status">The HTTP status code.</param>
/// <param name="Code">The stable, machine-readable error code written to <c>extensions.code</c>.</param>
/// <param name="Title">The problem title.</param>
/// <param name="Details">Optional structured details written to <c>extensions.details</c>.</param>
public sealed record MajalProblem(int Status, string Code, string Title, object? Details = null);

/// <summary>Configures custom exception mappings for <see cref="MajalExceptionHandler"/>.</summary>
public sealed class MajalExceptionHandlerOptions
{
    private readonly global::System.Collections.Generic.List<global::System.Func<global::System.Exception, MajalProblem?>> _mappers = [];

    /// <summary>
    /// Registers a custom mapping for exceptions assignable to <typeparamref name="TException"/>. Return
    /// <see langword="null"/> to fall through to later mappers and Majal's defaults.
    /// </summary>
    public MajalExceptionHandlerOptions Map<TException>(global::System.Func<TException, MajalProblem?> mapper)
        where TException : global::System.Exception
    {
        if (mapper is null) throw new global::System.ArgumentNullException(nameof(mapper));
        _mappers.Add(exception => exception is TException typed ? mapper(typed) : null);
        return this;
    }

    internal MajalProblem? TryMap(global::System.Exception exception)
    {
        foreach (var mapper in _mappers)
        {
            if (mapper(exception) is { } problem) return problem;
        }

        return null;
    }
}

/// <summary>
/// Converts Majal's domain exceptions and EF Core concurrency conflicts into RFC 7807 ProblemDetails responses:
/// <see cref="NotFoundException"/> → 404 (<c>not_found</c>),
/// <see cref="ConflictException"/> → 409,
/// <see cref="ForbiddenException"/> (including <see cref="ScopeViolationException"/>) → 403,
/// <see cref="DomainException"/> → 422,
/// and <see cref="global::Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException"/> → 409 (<c>concurrency</c>).
/// </summary>
public sealed class MajalExceptionHandler(
    global::Microsoft.AspNetCore.Http.IProblemDetailsService problemDetails,
    MajalExceptionHandlerOptions? options = null)
    : global::Microsoft.AspNetCore.Diagnostics.IExceptionHandler
{
    /// <inheritdoc />
    public async global::System.Threading.Tasks.ValueTask<bool> TryHandleAsync(
        global::Microsoft.AspNetCore.Http.HttpContext httpContext,
        global::System.Exception exception,
        global::System.Threading.CancellationToken cancellationToken)
    {
        var problem = options?.TryMap(exception) ?? exception switch
        {
            NotFoundException => new MajalProblem(
                global::Microsoft.AspNetCore.Http.StatusCodes.Status404NotFound,
                "not_found",
                exception.Message),
            ConflictException conflict => new MajalProblem(
                global::Microsoft.AspNetCore.Http.StatusCodes.Status409Conflict,
                conflict.Code,
                conflict.Message,
                conflict.Details),
            ForbiddenException forbidden => new MajalProblem(
                global::Microsoft.AspNetCore.Http.StatusCodes.Status403Forbidden,
                forbidden.Code,
                forbidden.Message,
                forbidden.Details),
            DomainException rule => new MajalProblem(
                global::Microsoft.AspNetCore.Http.StatusCodes.Status422UnprocessableEntity,
                rule.Code,
                rule.Message,
                rule.Details),
            global::Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException => new MajalProblem(
                global::Microsoft.AspNetCore.Http.StatusCodes.Status409Conflict,
                "concurrency",
                exception.Message),
            _ => null,
        };

        if (problem is null) return false;

        httpContext.Response.StatusCode = problem.Status;
        var details = new global::Microsoft.AspNetCore.Mvc.ProblemDetails
        {
            Status = problem.Status,
            Title = problem.Title,
        };
        details.Extensions["code"] = problem.Code;
        details.Extensions["details"] = problem.Details;

        return await problemDetails.TryWriteAsync(new global::Microsoft.AspNetCore.Http.ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = details,
        }).ConfigureAwait(false);
    }
}

/// <summary>Registers <see cref="MajalExceptionHandler"/> on an <see cref="IMajalBuilder"/>.</summary>
public static class MajalExceptionHandlerBuilderExtensions
{
    /// <summary>
    /// Registers ASP.NET Core ProblemDetails and <see cref="MajalExceptionHandler"/> to translate Majal domain
    /// exceptions and concurrency conflicts into RFC 7807 responses. Call <c>app.UseExceptionHandler()</c> in the pipeline.
    /// </summary>
    public static IMajalBuilder AddExceptionHandler(
        this IMajalBuilder builder,
        global::System.Action<MajalExceptionHandlerOptions>? configure = null)
    {
        if (builder is null) throw new global::System.ArgumentNullException(nameof(builder));

        var options = new MajalExceptionHandlerOptions();
        configure?.Invoke(options);

        var services = builder.Services;
        global::Microsoft.Extensions.DependencyInjection.ProblemDetailsServiceCollectionExtensions.AddProblemDetails(services);
        global::Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddSingleton(services, options);
        global::Microsoft.Extensions.DependencyInjection.ExceptionHandlerServiceCollectionExtensions.AddExceptionHandler<MajalExceptionHandler>(services);
        return builder;
    }
}
