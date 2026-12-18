using EShop.Persistence;
using Microsoft.AspNetCore.Mvc;
using Wolverine.Http;

namespace EShop.Modules.Products.Endpoints;

/// <summary>
/// Moves a single product to a new sort position using the generated <c>MoveTo(int)</c> method on <see cref="ISortable"/>.
/// </summary>
public static class MoveProductCommand
{
    public sealed record Request(int SortOrder);

    [Tags("Products")]
    [WolverinePatch("/products/{id:guid}/move")]
    public static async Task<IResult> Move(Guid id, Request request, [FromServices] EShopDbContext db, CancellationToken ct)
    {
        var product = await db.Products.GetAsync(id, ct);
        product.MoveTo(request.SortOrder);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }
}
