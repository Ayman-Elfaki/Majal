using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Majal;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.OpenApi;

namespace Microsoft.Extensions.DependencyInjection
{
    public static class MajalOpenApiExtensions
    {
        /// <summary>
        /// Describes the endpoint features in the OpenAPI document, which <c>app.MapOpenApi()</c> then serves: requests field
        /// by field, value objects and ids as the values they are sent as, enums by name, and the problems to expect.
        /// </summary>
        public static MajalBuilder UseOpenApi(this MajalBuilder majal, string documentName = "v1", Action<OpenApiOptions>? configure = null)
        {
            majal.Services.TryAddEnumerable(ServiceDescriptor.Transient<IApiDescriptionProvider, SliceDescriptions>());
            majal.Services.AddOpenApi(documentName, options =>
            {
                options.CreateSchemaReferenceId = new SchemaNames().Of;
                options.AddSchemaTransformer(SliceSchemas.DescribeAsync);
                options.AddOperationTransformer(SliceOperations.DescribeAsync);
                configure?.Invoke(options);
            });
            return majal;
        }
    }
}

namespace Majal
{
    /// <summary>Which slice an endpoint runs.</summary>
    internal sealed record SliceMetadata(EndpointSlice Slice);

    /// <summary>Slices are not methods with parameters, so the framework does not find them by itself.</summary>
    internal sealed class SliceDescriptions(EndpointDataSource endpoints) : IApiDescriptionProvider
    {
        public int Order => 0;

        public void OnProvidersExecuting(ApiDescriptionProviderContext context)
        {
            foreach (var endpoint in endpoints.Endpoints.OfType<RouteEndpoint>())
            {
                if (endpoint.Metadata.GetMetadata<SliceMetadata>() is not { Slice: var slice }
                    || endpoint.Metadata.GetMetadata<IExcludeFromDescriptionMetadata>() is { ExcludeFromDescription: true }) continue;
                var description = new ApiDescription
                {
                    HttpMethod = slice.Method,
                    RelativePath = endpoint.RoutePattern.RawText?.TrimStart('/'),
                    GroupName = endpoint.Metadata.GetMetadata<IEndpointGroupNameMetadata>()?.EndpointGroupName,
                    ActionDescriptor = new ActionDescriptor { DisplayName = endpoint.DisplayName, EndpointMetadata = [.. endpoint.Metadata] },
                };
                foreach (var response in ResponsesOf(slice)) description.SupportedResponseTypes.Add(response);
                context.Results.Add(description);
            }
        }

        public void OnProvidersExecuted(ApiDescriptionProviderContext context)
        {
        }

        private static IEnumerable<ApiResponseType> ResponsesOf(EndpointSlice slice)
        {
            if (!slice.OnlyCreates)
            {
                yield return slice.ResponseType is { } type
                    ? Response(StatusCodes.Status200OK, type, "application/json")
                    : new ApiResponseType { StatusCode = StatusCodes.Status204NoContent, Type = typeof(void) };
            }

            if (slice.CreatedType is { } created) yield return Response(StatusCodes.Status201Created, created, "application/json");
            if (slice.Fields.Count > 0) yield return Problem(StatusCodes.Status400BadRequest);
            if (!slice.IsPublic) yield return Problem(StatusCodes.Status401Unauthorized);
            if (!slice.IsPublic) yield return Problem(StatusCodes.Status403Forbidden);
            if (slice.CanMiss || slice.ReadsOnly) yield return Problem(StatusCodes.Status404NotFound);
            // Somebody else can always be first, so a client has to expect it of any change.
            if (!slice.ReadsOnly || slice.CanConflict) yield return Problem(StatusCodes.Status409Conflict);
            if (!slice.ReadsOnly) yield return Problem(StatusCodes.Status422UnprocessableEntity);

            static ApiResponseType Problem(int status) => Response(status, typeof(ProblemDetails), "application/problem+json");

            static ApiResponseType Response(int status, Type type, string mediaType) =>
                new() { StatusCode = status, Type = type, ApiResponseFormats = [new ApiResponseFormat { MediaType = mediaType }] };
        }
    }

    internal static class SliceOperations
    {
        /// <summary>A field that can be left out can be sent as null too.</summary>
        public static void AllowNull(OpenApiSchema schema)
        {
            if (schema.Type is null) return;
            schema.Type |= JsonSchemaType.Null;
            if (schema.Enum is { Count: > 0 } names && !names.Contains(JsonNullSentinel.JsonNull)) names.Add(JsonNullSentinel.JsonNull);
        }

        /// <summary>
        /// Adds the request: what is in the route from there, the rest from the query or, when the method has a body, from a
        /// JSON object.
        /// </summary>
        public static async Task DescribeAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
        {
            if (context.Description.ActionDescriptor.EndpointMetadata.OfType<SliceMetadata>().FirstOrDefault() is not { Slice: var slice }) return;
            var route = RoutePatternFactory.Parse(context.Description.RelativePath ?? "").Parameters.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var hasBody = slice.Method is not ("GET" or "DELETE");
            var body = new OpenApiSchema { Type = JsonSchemaType.Object, Properties = new Dictionary<string, IOpenApiSchema>(), Required = new HashSet<string>() };
            foreach (var field in slice.Fields)
            {
                var schema = await context.GetOrCreateSchemaAsync(field.Type, null, cancellationToken);
                if (route.Contains(field.Name) || !hasBody)
                {
                    var isRoute = route.Contains(field.Name);
                    (operation.Parameters ??= []).Add(new OpenApiParameter
                    {
                        Name = field.Name, In = isRoute ? ParameterLocation.Path : ParameterLocation.Query, Required = isRoute || field.IsRequired, Schema = schema,
                    });
                    continue;
                }

                if (!field.IsRequired) AllowNull(schema);
                body.Properties[field.Name] = schema;
                if (field.IsRequired) body.Required.Add(field.Name);
            }

            if (body.Properties.Count == 0) return;
            operation.RequestBody = new OpenApiRequestBody
            {
                Required = body.Required.Count > 0,
                Content = new Dictionary<string, IOpenApiMediaType> { ["application/json"] = new OpenApiMediaType { Schema = body } },
            };
        }
    }

    /// <summary>
    /// Names schemas so that no two types share one: <c>PayOrder.Response</c> is <c>PayOrderResponse</c>, a page of
    /// <c>ListOrders.Item</c> is <c>PageOfListOrdersItem</c>, and what still clashes, like a feature of the same name in two
    /// modules, gets its namespace in front.
    /// </summary>
    internal sealed class SchemaNames
    {
        private readonly ConcurrentDictionary<string, Type> _taken = new();

        public string? Of(JsonTypeInfo type)
        {
            // The framework knows which types are written in place; so are value objects.
            if (SliceSchemas.ValueOf(type.Type) is not null || OpenApiOptions.CreateDefaultSchemaReferenceId(type) is null) return null;
            var own = Nullable.GetUnderlyingType(type.Type) ?? type.Type;
            var name = NameOf(own);
            return _taken.GetOrAdd(name, own) == own ? name : own.Namespace?.Replace(".", "") + name;
        }

        private static string NameOf(Type type)
        {
            if (type.IsArray) return "ArrayOf" + NameOf(type.GetElementType()!);
            var owner = type.DeclaringType is { } declaring ? NameOf(declaring) : "";
            var name = owner + type.Name.Split('`')[0];
            return type.IsGenericType ? name + "Of" + string.Join("And", type.GetGenericArguments().Select(NameOf)) : name;
        }
    }

    /// <summary>Describes types as the slices send them.</summary>
    internal static class SliceSchemas
    {
        public static async Task DescribeAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
        {
            var type = Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) ?? context.JsonTypeInfo.Type;
            var isNullable = type != context.JsonTypeInfo.Type || context.JsonPropertyInfo is { IsGetNullable: true };
            if (ValueOf(type) is { } value)
            {
                var inner = await context.GetOrCreateSchemaAsync(value, null, cancellationToken);
                (schema.Type, schema.Format) = (inner.Type, inner.Format);
                if (isNullable) SliceOperations.AllowNull(schema);
            }
            else if (type.IsEnum)
            {
                schema.Type = JsonSchemaType.String;
                schema.Enum = [.. Enum.GetNames(type).Select(name => (JsonNode)name)];
                if (isNullable) SliceOperations.AllowNull(schema);
            }
            else if (type == typeof(ProblemDetails) && schema.Properties is { } properties)
            {
                properties["code"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "What went wrong, for programs." };
                properties["errors"] = new OpenApiSchema { Type = JsonSchemaType.Array, Items = await context.GetOrCreateSchemaAsync(typeof(Invalid), null, cancellationToken) };
            }

            // Numbers may be sent as texts, but no answer has them so.
            if (schema.Type is { } kind && (kind & (JsonSchemaType.Integer | JsonSchemaType.Number)) != 0 && kind.HasFlag(JsonSchemaType.String))
                (schema.Type, schema.Pattern) = (kind & ~JsonSchemaType.String, null);
        }

        public static Type? ValueOf(Type type) => (Nullable.GetUnderlyingType(type) ?? type).GetInterfaces()
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IValueObject<,>))?.GenericTypeArguments[1];
    }
}
