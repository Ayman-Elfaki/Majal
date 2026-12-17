using System.Text.Json.Serialization;
using EShop.Modules.Products.Entities;
using EShop.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Wolverine.Http;

namespace EShop.Modules.Products.Endpoints;

/// <summary>Lists active, sort-ordered products.</summary>
public static class GetProductsQuery
{
    public sealed record ProductTranslationDto(string Name, string Description, string Locale);

    [JsonPolymorphic]
    [JsonDerivedType(typeof(PhysicalProductDto), "physicalProduct")]
    [JsonDerivedType(typeof(DigitalProductDto), "digitalProduct")]
    public abstract record ProductDto(
        string Sku,
        decimal PriceAmount,
        string PriceCurrency,
        Guid CategoryId,
        IReadOnlyList<string> Tags,
        IReadOnlyList<ProductTranslationDto> Translations,
        uint InitialStockQuantity)
    {
        public static ProductDto FromEntity(Product product) => product switch
        {
            PhysicalProduct p => new PhysicalProductDto(
                (string)p.Sku,
                p.Price.Amount,
                p.Price.Currency,
                p.CategoryId,
                p.TagList.Values,
                p.Translations.Select(t => new ProductTranslationDto(t.Name, t.Description, t.Locale)).ToList(),
                p.StockQuantity,
                p.WeightKg),
            DigitalProduct d => new DigitalProductDto(
                (string)d.Sku,
                d.Price.Amount,
                d.Price.Currency,
                d.CategoryId,
                d.TagList.Values,
                d.Translations.Select(t => new ProductTranslationDto(t.Name, t.Description, t.Locale)).ToList(),
                d.StockQuantity,
                d.DownloadUrl),
            _ => throw new InvalidOperationException($"Unknown product type: {product.GetType().Name}")
        };
    }

    public sealed record PhysicalProductDto(
        string Sku,
        decimal PriceAmount,
        string PriceCurrency,
        Guid CategoryId,
        IReadOnlyList<string> Tags,
        IReadOnlyList<ProductTranslationDto> Translations,
        uint InitialStockQuantity,
        decimal WeightKg) : ProductDto(Sku, PriceAmount, PriceCurrency, CategoryId, Tags, Translations, InitialStockQuantity);

    public sealed record DigitalProductDto(
        string Sku,
        decimal PriceAmount,
        string PriceCurrency,
        Guid CategoryId,
        IReadOnlyList<string> Tags,
        IReadOnlyList<ProductTranslationDto> Translations,
        uint InitialStockQuantity,
        string DownloadUrl) : ProductDto(Sku, PriceAmount, PriceCurrency, CategoryId, Tags, Translations, InitialStockQuantity);

    public class ResponseDto
    {
        public Guid Id { get; init; }
        public int SortOrder { get; init; }
        public required ProductDto Product { get; init; }
        public DateTimeOffset CreatedAt { get; init; }
        public DateTimeOffset UpdatedAt { get; init; }
    }

    [Tags("Products")]
    [WolverineGet("/products")]
    public static async Task<IResult> List([FromServices] EShopDbContext db, CancellationToken ct)
    {
        var products = await db.Products
            .AsNoTracking()
            .AsSplitQuery()
            .Include(p => p.Category)
            .Include(p => p.Translations)
            .OrderBy(p => p.SortOrder)
            .ToListAsync(ct);

        var results = products.Select(p => new ResponseDto
        {
            Id = p.Id,
            SortOrder = p.SortOrder,
            CreatedAt = p.CreatedAt,
            UpdatedAt = p.UpdatedAt,
            Product = ProductDto.FromEntity(p)
        });

        return Results.Ok(results);
    }
}
