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
        var served = document.ToJsonString(new JsonSerializerOptions { WriteIndented = true, NewLine = "\n" }) + "\n";

        var copy = Path.Combine(Root(), "samples", "EShop.Web", "schemas", "eshop.json");
        if (Environment.GetEnvironmentVariable("MAJAL_UPDATE_SNAPSHOTS") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            await File.WriteAllTextAsync(copy, served, TestContext.Current.CancellationToken);
        }

        Assert.True(File.Exists(copy) && (await File.ReadAllTextAsync(copy, TestContext.Current.CancellationToken)).ReplaceLineEndings("\n") == served,
            "The API has changed. Run this test with MAJAL_UPDATE_SNAPSHOTS=1, and look at what it means for samples/EShop.Web.");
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
