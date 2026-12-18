using System.Text.Json.Serialization;
using EShop.Modules.Products.Entities;
using EShop.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Wolverine.Http;

namespace EShop.Modules.Products.Endpoints;

/// <summary>Lists discontinued (deleted) products, bypassing the default SoftDeletable query filter.</summary>
public static class ListDeletedProductsQuery
{
    [JsonPolymorphic]
    [JsonDerivedType(typeof(DeletedPhysicalProductDto), "physicalProduct")]
    [JsonDerivedType(typeof(DeletedDigitalProductDto), "digitalProduct")]
    public abstract record ProductDto(
        Guid Id,
        string Sku,
        decimal PriceAmount,
        string PriceCurrency,
        Guid CategoryId,
        IReadOnlyList<string> Tags,
        uint InitialStockQuantity)
    {
        public static ProductDto FromEntity(Product product) => product switch
        {
            PhysicalProduct p => new DeletedPhysicalProductDto(
                p.Id,
                (string)p.Sku,
                p.Price.Amount,
                p.Price.Currency,
                p.CategoryId,
                p.TagList.Values,
                p.StockQuantity,
                p.WeightKg),
            DigitalProduct d => new DeletedDigitalProductDto(
                d.Id,
                (string)d.Sku,
                d.Price.Amount,
                d.Price.Currency,
                d.CategoryId,
                d.TagList.Values,
                d.StockQuantity,
                d.DownloadUrl),
            _ => throw new InvalidOperationException($"Unknown product type: {product.GetType().Name}")
        };
    }

    public sealed record DeletedPhysicalProductDto(
        Guid Id,
        string Sku,
        decimal PriceAmount,
        string PriceCurrency,
        Guid CategoryId,
        IReadOnlyList<string> Tags,
        uint InitialStockQuantity,
        decimal WeightKg) : ProductDto(Id, Sku, PriceAmount, PriceCurrency, CategoryId, Tags, InitialStockQuantity);

    public sealed record DeletedDigitalProductDto(
        Guid Id,
        string Sku,
        decimal PriceAmount,
        string PriceCurrency,
        Guid CategoryId,
        IReadOnlyList<string> Tags,
        uint InitialStockQuantity,
        string DownloadUrl) : ProductDto(Id, Sku, PriceAmount, PriceCurrency, CategoryId, Tags, InitialStockQuantity);

    [Tags("Products")]
    [WolverineGet("/admin/products/deleted")]
    public static async Task<IResult> List([FromServices] EShopDbContext db, CancellationToken ct)
    {
        var products = await db.Products
            .AsNoTracking()
            .IgnoreQueryFilters(MajalQueryFilters.SoftDeleteOnly)
            .ToListAsync(ct);

        return Results.Ok(products.Select(ProductDto.FromEntity));
    }
}
