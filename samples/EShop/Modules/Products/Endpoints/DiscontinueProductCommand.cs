using EShop.Persistence;
using Microsoft.AspNetCore.Mvc;
using Wolverine.Http;

namespace EShop.Modules.Products.Endpoints;

/// <summary>
/// Discontinues a product. <c>Remove</c> here is intercepted by Majal's SoftDeleteSaveChangesInterceptor
/// and turned into an <c>IsDeleted = true</c> update rather than a real delete.
/// </summary>
public class DiscontinueProductCommand
{
    [Tags("Products")]
    [WolverineDelete("/products/{id:guid}")]
    public static async Task<IResult> Discontinue(Guid id, [FromServices] EShopDbContext db, CancellationToken ct)
    {
        var product = await db.Products.FindAsync([id], ct);
        if (product is null) return Results.NotFound();

        db.Products.Remove(product);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }
}
