using Lookups;
using Majal.Testing;

namespace Majal.FunctionalTests.Testing;

public sealed record Shelfmark(string Code, int Floor);

[Lookup("/shelves")]
public static partial class Shelves
{
    public static ValueList<Shelfmark> All { get; } = [new("A", 1), new("B", 2)];
}

/// <summary>Features that the generator of another package made belong to the module like those of Majal.</summary>
public sealed class ContributionTests
{
    [Fact]
    public async Task Another_package_adds_endpoints_to_a_module()
    {
        await using var app = await TestApp<LoanDb>.StartAsync(majal => majal.Module<LoanModule>());

        Assert.Equal(Shelves.All, (await app.WhenAsync(new Shelves.Request())).Returned<IReadOnlyList<Shelfmark>>());
    }
}
