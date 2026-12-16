using EShop.Persistence;
using Microsoft.AspNetCore.Mvc;
using Wolverine.Http;

namespace EShop.Modules.Categories.Endpoints;

/// <summary>
/// Browses categories by name a page at a time with Majal's keyset pagination: the client passes the page's
/// <c>endCursor</c> as <c>after</c> (or its <c>startCursor</c> as <c>before</c>), so deep pages cost the same as the
/// first and deleting a row never breaks a cursor. The name is a <c>CategoryName</c> value object; its generated
/// comparison operators let EF Core compare the column.
/// </summary>
public static class BrowseCategoriesQuery
{
    public sealed record CategoryRow(Guid Id, string Name);

    [Tags("Categories")]
    [WolverineGet("/categories/browse")]
    public static async Task<IResult> Browse(
        [FromServices] EShopDbContext db,
        [FromQuery] string? after,
        [FromQuery] string? before,
        CancellationToken ct,
        [FromQuery] int size = 20)
    {
        var page = await db.Categories.ToKeysetPageAsync(
            new KeysetRequest(after, before, Math.Clamp(size, 1, 100)),
            order => order.Ascending(c => c.Name),
            c => new CategoryRow(c.Id, c.Name.Value),
            ct);

        return Results.Ok(page);
    }
}
