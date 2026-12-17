using EShop.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Wolverine.Http;

namespace EShop.Modules.Categories.Endpoints;

/// <summary>
/// Lists all categories (callers need this to discover a valid <c>categoryId</c> before creating a product).
/// </summary>
public static class ListCategoriesQuery
{
    public sealed class AdminCategoryTranslationDto
    {
        public string Locale { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
    }

    public sealed class AdminCategoryDto
    {
        public Guid Id { get; init; }
        public string Name { get; init; } = string.Empty;
        public IReadOnlyList<AdminCategoryTranslationDto> Translations { get; init; } = [];
    }

    [Tags("Categories")]
    [WolverineGet("/categories")]
    public static async Task<IResult> List([FromServices] EShopDbContext db, CancellationToken ct)
    {
        var categories = await db.Categories.Include(c => c.Translations).ToListAsync(ct);

        var results = categories.Select(c => new
        {
            c.Id,
            Category = new AdminCategoryDto
            {
                Id = c.Id,
                Name = c.Name,
                Translations = c.Translations.Select(t => new AdminCategoryTranslationDto
                {
                    Locale = t.Locale,
                    Description = t.Description
                }).ToList()
            }
        });

        return Results.Ok(results);
    }
}
