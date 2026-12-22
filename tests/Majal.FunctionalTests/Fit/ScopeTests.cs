using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Majal.FunctionalTests.Fit;

public sealed class ScopeTests
{
    [Fact]
    public async Task A_scope_that_nobody_registered_shows_nothing()
    {
        await using var services = new ServiceCollection()
            .AddMajal(majal => majal.Module<VenueModule>().UseEntityFrameworkCore<VenueDb>(db => db.UseSqlite("Data Source=:memory:"))).BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();

        var error = await Assert.ThrowsAnyAsync<Exception>(() => scope.ServiceProvider.GetRequiredService<IQueryable<OrderRow>>().ToListAsync(TestContext.Current.CancellationToken));

        Assert.Contains("Register an IScope<BranchId>", error.ToString());
    }
}
