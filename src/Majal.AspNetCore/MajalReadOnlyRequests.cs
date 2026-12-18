namespace Majal;

#nullable enable

/// <summary>
/// An <see cref="IMajalReadOnlyHint"/> for ASP.NET Core: a <c>GET</c>, <c>HEAD</c> or <c>OPTIONS</c> request only reads.
/// Outside a request (a background job), it says nothing, so the context tracks and saves as usual.
/// </summary>
public sealed class MajalReadOnlyRequestHint(global::Microsoft.AspNetCore.Http.IHttpContextAccessor accessor) : IMajalReadOnlyHint
{
    /// <inheritdoc />
    public bool IsReadOnly => accessor.HttpContext?.Request.Method is { } method &&
                              (global::Microsoft.AspNetCore.Http.HttpMethods.IsGet(method) ||
                               global::Microsoft.AspNetCore.Http.HttpMethods.IsHead(method) ||
                               global::Microsoft.AspNetCore.Http.HttpMethods.IsOptions(method));
}

/// <summary>Registers <see cref="MajalReadOnlyRequestHint"/> on an <see cref="IMajalBuilder"/>.</summary>
public static class MajalReadOnlyRequestsBuilderExtensions
{
    /// <summary>
    /// Makes every <see cref="MajalDbContext{TLocale}"/> created for a <c>GET</c>, <c>HEAD</c> or <c>OPTIONS</c> request
    /// read-only: its queries don't track, and <c>SaveChanges</c> throws a <see cref="MajalReadOnlyException"/>.
    /// </summary>
    public static IMajalBuilder AddReadOnlyRequests(this IMajalBuilder builder)
    {
        if (builder is null) throw new global::System.ArgumentNullException(nameof(builder));
        global::Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddSingleton<
            global::Microsoft.AspNetCore.Http.IHttpContextAccessor, global::Microsoft.AspNetCore.Http.HttpContextAccessor>(builder.Services);
        return builder.AddReadOnlyHint<MajalReadOnlyRequestHint>();
    }
}
