using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Majal.FunctionalTests;

/// <summary>The sample's web application takes its types from a copy of the document that the API serves.</summary>
public sealed class ShopDocumentTests(SqliteShop shop) : IClassFixture<SqliteShop>
{
    [Fact]
    public async Task The_copy_that_the_web_application_uses_is_up_to_date()
    {
        using var client = shop.CreateClient();
        var document = (await client.GetFromJsonAsync<JsonObject>("/openapi/v1.json", TestContext.Current.CancellationToken))!;
        // Where it runs is none of the document's business.
        document.Remove("servers");
        // Nor is the computer. ASP.NET Core sorts the schemas by its culture, so Payment and PayOrderResponse can change places,
        // and ends the lines of a description as its system does.
        var components = document["components"]!.AsObject();
        components["schemas"] = new JsonObject(components["schemas"]!.AsObject().OrderBy(s => s.Key, StringComparer.Ordinal)
            .Select(s => KeyValuePair.Create(s.Key, s.Value?.DeepClone())));
        var served = document.ToJsonString(new JsonSerializerOptions { WriteIndented = true, NewLine = "\n" }).Replace(@"\r\n", @"\n", StringComparison.Ordinal) + "\n";

        var copy = Path.Combine(Root(), "samples", "EShop.Web", "schemas", "eshop.json");
        if (Environment.GetEnvironmentVariable("MAJAL_UPDATE_SNAPSHOTS") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            await File.WriteAllTextAsync(copy, served, TestContext.Current.CancellationToken);
        }

        var stored = File.Exists(copy) ? (await File.ReadAllTextAsync(copy, TestContext.Current.CancellationToken)).ReplaceLineEndings("\n") : "";
        var (line, now, was) = served.Split('\n').Zip(stored.Split('\n')).Index().Where(l => l.Item.First != l.Item.Second)
            .Select(l => (l.Index + 1, l.Item.First, l.Item.Second)).FirstOrDefault();
        Assert.True(stored == served, $"""
            The API has changed. Run this test with MAJAL_UPDATE_SNAPSHOTS=1, and look at what it means for samples/EShop.Web.
            Line {line} is {now}
            and was {was}
            """);
    }

    private static string Root()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Majal.slnx"))) return directory.FullName;
        }

        throw new InvalidOperationException("The tests run outside of the repository.");
    }
}
