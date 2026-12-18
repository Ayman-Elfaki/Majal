using EShop.Modules.Products.Entities;
using EShop.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Wolverine.Http;

namespace EShop.Modules.Products.Endpoints;

/// <summary>Lists product translations across every locale, bypassing the default Translatable query filter.</summary>
public static class ListProductTranslationsQuery
{
    public sealed class ProductTranslationDto
    {
        public Guid Id { get; init; }
        public string Name { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public string Locale { get; init; } = string.Empty;
    }

    [Tags("Products")]
    [WolverineGet("/admin/products/translations")]
    public static async Task<IResult> List([FromServices] EShopDbContext db, CancellationToken ct)
    {
        var translations = await db.Set<ProductTranslation>()
            .IgnoreQueryFilters(MajalQueryFilters.TranslationOnly)
            .ToListAsync(ct);

        var result = translations.Select(t => new ProductTranslationDto
        {
            Id = t.Id,
            Name = t.Name,
            Description = t.Description,
            Locale = t.Locale
        });

        return Results.Ok(result);
    }
}
