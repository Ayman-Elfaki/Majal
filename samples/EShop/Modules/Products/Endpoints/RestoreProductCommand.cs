using EShop.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Wolverine.Http;

namespace EShop.Modules.Products.Endpoints;

/// <summary>
/// Restores a soft-deleted product by lifting only the <see cref="MajalQueryFilters.SoftDeleteOnly"/> filter
/// and calling the generated <c>Restore()</c> method.
/// </summary>
public static class RestoreProductCommand
{
    [Tags("Products")]
    [WolverinePost("/products/{id:guid}/restore")]
    public static async Task<IResult> Restore(Guid id, [FromServices] EShopDbContext db, CancellationToken ct)
    {
        var product = await db.Products
            .IgnoreQueryFilters(MajalQueryFilters.SoftDeleteOnly)
            .GetAsync(id, ct);

        product.Restore();
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }
}
