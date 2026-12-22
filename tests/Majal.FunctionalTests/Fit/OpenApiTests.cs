using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Majal.FunctionalTests.Fit;

public sealed class OpenApiTests(SqliteVenue venue) : IClassFixture<SqliteVenue>
{
    private static readonly JsonSerializerOptions Compact = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [Fact]
    public async Task Types_of_the_same_name_have_schemas_of_their_own()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddMajal(majal => majal.Module<Left.LeftModule>().Module<Right.RightModule>().UseOpenApi());
        await using var app = builder.Build();
        app.MapMajal();
        app.MapOpenApi();
        await app.StartAsync(TestContext.Current.CancellationToken);

        var document = await app.GetTestClient().GetFromJsonAsync<JsonElement>("/openapi/v1.json", TestContext.Current.CancellationToken);

        Assert.Equal("one", FieldOf("/left/a"));
        Assert.Equal("two", FieldOf("/left/b"));
        Assert.Equal("three", FieldOf("/right/a"));

        string FieldOf(string path)
        {
            var page = Follow(document.GetProperty("paths").GetProperty(path).GetProperty("get").GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("schema"));
            return Follow(page.GetProperty("properties").GetProperty("items").GetProperty("items")).GetProperty("properties").EnumerateObject().Single().Name;
        }

        JsonElement Follow(JsonElement schema) => schema.TryGetProperty("$ref", out var reference)
            ? document.GetProperty("components").GetProperty("schemas").GetProperty(reference.GetString()!.Split('/')[^1])
            : schema;
    }

    private async Task<JsonElement> At(params string[] path)
    {
        var element = await venue.Anonymous.GetFromJsonAsync<JsonElement>("/openapi/v1.json", TestContext.Current.CancellationToken);
        return path.Aggregate(element, (current, name) => current.GetProperty(name));
    }

    private static string Text(JsonElement element) => JsonSerializer.Serialize(element, Compact);

    [Fact]
    public async Task Every_feature_is_described_once_under_its_module()
    {
        var descriptions = venue.Services.GetRequiredService<IApiDescriptionGroupCollectionProvider>().ApiDescriptionGroups.Items.SelectMany(g => g.Items).ToList();
        Assert.Equal(descriptions.Count, descriptions.DistinctBy(d => (d.HttpMethod, d.RelativePath)).Count());

        var place = await At("paths", "/orders", "post");
        Assert.Equal("venue_PlaceOrder", place.GetProperty("operationId").GetString());
        Assert.Equal("""["venue"]""", Text(place.GetProperty("tags")));
        Assert.Equal(["201", "400", "401", "403", "409", "422"], place.GetProperty("responses").EnumerateObject().Select(r => r.Name));
        // The coupon has to be enabled, which is the one thing a query can be in conflict with.
        Assert.Equal(["200", "400", "404", "409"], await StatusesAsync("/coupons/{code}/quote", "get"));
        // The first round opens the tab and the next ones find it.
        Assert.Equal(["200", "201", "400", "401", "403", "409", "422"], await StatusesAsync("/tabs", "post"));
        Assert.Equal(["201", "204", "400", "401", "403", "404", "409", "422"], (await StatusesAsync("/tabs/{id}/restart", "post")).Order());
        Assert.True((await At("paths")).TryGetProperty("/health", out _));

        async Task<IEnumerable<string>> StatusesAsync(string path, string method) => (await At("paths", path, method, "responses")).EnumerateObject().Select(r => r.Name);
    }

    [Fact]
    public async Task Fields_are_where_the_slice_reads_them()
    {
        var quote = await At("paths", "/coupons/{code}/quote", "get", "parameters");
        Assert.Equal("""[{"name":"code","in":"path","required":true,"schema":{"type":"string"}},{"name":"total","in":"query","required":true,"schema":{"type":"number","format":"double"}}]""", Text(quote));

        var note = await At("paths", "/orders/{id}/notes", "put");
        Assert.Equal("""[{"name":"id","in":"path","required":true,"schema":{"type":"string","format":"uuid"}}]""", Text(note.GetProperty("parameters")));
        Assert.Equal("""{"type":"object","properties":{"notes":{"type":["null","string"]}}}""",
            Text(note.GetProperty("requestBody").GetProperty("content").GetProperty("application/json").GetProperty("schema")));

        var body = await At("paths", "/orders", "post", "requestBody", "content", "application/json", "schema");
        Assert.Equal("""["branch","items"]""", Text(body.GetProperty("required")));
        Assert.Equal("""["id","name","unitPrice","quantity"]""", Text(body.GetProperty("properties").GetProperty("items").GetProperty("items").GetProperty("required")));
    }

    [Fact]
    public async Task Answers_are_described_as_they_are_sent()
    {
        Assert.Equal("""{"off":{"type":"number","format":"double"},"kind":{"$ref":"#/components/schemas/DiscountKind"},"capped":{"oneOf":[{"type":"null"},{"$ref":"#/components/schemas/DiscountKind"}]},"atMost":{"type":["null","number"],"format":"double"}}""",
            Text(await At("components", "schemas", "Quote", "properties")));
        Assert.Equal("""{"enum":["Percent","Amount"],"type":"string"}""", Text(await At("components", "schemas", "DiscountKind")));
        Assert.True((await At("components", "schemas", "ProblemDetails", "properties")).TryGetProperty("code", out _));
        Assert.Equal("""{"$ref":"#/components/schemas/PageOfOrderView"}""", Text(await At("paths", "/orders", "get", "responses", "200", "content", "application/json", "schema")));
    }
}
