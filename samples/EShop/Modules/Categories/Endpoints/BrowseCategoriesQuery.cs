using EShop.Persistence;
using Microsoft.AspNetCore.Mvc;
using Wolverine.Http;

namespace EShop.Modules.Categories.Endpoints;

/// <summary>
/// Browses categories by name a page at a time with Majal's keyset pagination: the client passes the id of the last
/// row it has as <c>after</c> (or of the first as <c>before</c>), so deep pages cost the same as the first. The name
/// is a <c>CategoryName</c> value object; its generated comparison operators let EF Core compare the column.
/// </summary>
public static class BrowseCategoriesQuery
{
    public sealed record CategoryRow(Guid Id, string Name);

    [Tags("Categories")]
    [WolverineGet("/categories/browse")]
    public static async Task<IResult> Browse(
        [FromServices] EShopDbContext db,
        [FromQuery] Guid? after,
        [FromQuery] Guid? before,
        CancellationToken ct,
        [FromQuery] int size = 20)
    {
        var page = await db.Categories.ToKeysetPageAsync(
            new KeysetRequest<Guid>(after, before, Math.Clamp(size, 1, 100)),
            order => order.Ascending(c => c.Name),
            query => query.Select(c => new CategoryRow(c.Id, c.Name.Value)),
            ct);

        return Results.Ok(page);
    }
}
