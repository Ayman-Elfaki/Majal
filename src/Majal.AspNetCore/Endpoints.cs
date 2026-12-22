using System.Text.Json;
using Majal;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Builder
{
    public static class MajalEndpointRouteBuilderExtensions
    {
        /// <summary>Maps the endpoint features of every module. Returns the group, to add a prefix's conventions to all.</summary>
        public static RouteGroupBuilder MapMajal(this IEndpointRouteBuilder app, string prefix = "")
        {
            var group = app.MapGroup(prefix);
            app.ServiceProvider.GetRequiredService<MajalModules>().Accept(new EndpointMapping(group));
            return group;
        }

        private sealed class EndpointMapping(RouteGroupBuilder group) : IModuleVisitor
        {
            private string? _module;

            void IModuleVisitor.Module<TModule>() => _module = TModule.Name;

            void IModuleVisitor.Endpoint<TSlice>()
            {
                var slice = (EndpointSlice)(object)new TSlice();
                group.MapMethods(slice.Route, [slice.Method], http => SliceEndpoint.RunAsync(slice, http))
                    // Two modules can have a feature of the same name.
                    .WithName($"{_module}_{slice.Name}")
                    .WithTags(_module!)
                    .WithMetadata(new SliceMetadata(slice));
            }
        }
    }
}

namespace Majal
{
    /// <summary>Between HTTP and a slice: route, query and body in; a status with JSON or ProblemDetails out.</summary>
    internal static class SliceEndpoint
    {
        public static async Task RunAsync(EndpointSlice slice, HttpContext http) => await WriteAsync(
            await slice.RunAsync(() => ReadAsync(http), new SliceContext(http.RequestServices, http.User), http.RequestAborted), http);

        private static async Task<FieldReader> ReadAsync(HttpContext http)
        {
            JsonElement? body = null;
            // Some clients name the content type even when they send nothing.
            if (http.Request.HasJsonContentType() && http.Features.Get<IHttpRequestBodyDetectionFeature>() is not { CanHaveBody: false })
            {
                try
                {
                    body = await http.Request.ReadFromJsonAsync<JsonElement>(http.RequestAborted);
                }
                catch (JsonException)
                {
                    return FieldReader.Unreadable("The body is not valid JSON.");
                }
            }

            return FieldReader.Create(name =>
                http.Request.RouteValues.TryGetValue(name, out var route) && route is not null ? FieldReader.FromText(route.ToString()!)
                : body is { } json ? FieldReader.FromObject(json, name)
                : http.Request.Query.TryGetValue(name, out var query) ? FieldReader.FromText(query.ToString())
                : null);
        }

        private static Task WriteAsync(SliceResult result, HttpContext http) => (result switch
        {
            Completed { Body: null } => Results.NoContent(),
            Completed { Body: var body, Created: true } => Results.Json(body, FieldReader.JsonOptions, statusCode: StatusCodes.Status201Created),
            Completed { Body: var body } => Results.Json(body, FieldReader.JsonOptions),
            Rejected rejected => Problem(StatusCodes.Status400BadRequest, "invalid", "The request is not valid.", rejected.Errors),
            Unauthenticated => Problem(StatusCodes.Status401Unauthorized, "unauthenticated", "Sign in first."),
            Refused refused => Problem(refused.Kind switch
            {
                RefusalKind.Conflict => StatusCodes.Status409Conflict,
                RefusalKind.NotFound => StatusCodes.Status404NotFound,
                RefusalKind.Forbidden => StatusCodes.Status403Forbidden,
                _ => StatusCodes.Status422UnprocessableEntity,
            }, refused.Code, refused.Message),
        }).ExecuteAsync(http);

        private static IResult Problem(int status, string code, string title, IReadOnlyList<Invalid>? errors = null)
        {
            var problem = new ProblemDetails { Status = status, Title = title, Extensions = { ["code"] = code } };
            if (errors is not null) problem.Extensions["errors"] = errors;
            return Results.Problem(problem);
        }
    }
}
