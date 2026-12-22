using EShop.Shared;
using Microsoft.EntityFrameworkCore;

namespace EShop.Catalog;

public sealed record VariantView(Sku Sku, ProductName Name, Money Price, int InStock);

public sealed record ProductView(ProductId Id, ProductName Name, IReadOnlyList<VariantView> Variants);

[Feature]
public static partial class ListProducts
{
    [Get("/products"), Public]
    public sealed record Request(string? Search = null, string? After = null, string? Before = null, int Size = 20);

    [Handle]
    private static Task<Answer<Page<ProductView>>> Handle(Request request, IQueryable<ProductRow> products, CancellationToken ct)
    {
        if (request.Search?.ToLowerInvariant() is { Length: > 0 } search) products = products.Where(p => p.Name.Value.ToLower().Contains(search) || p.Variants.Any(v => v.Sku.Value.ToLower().Contains(search)));
        return products.ToPageAsync(new PageRequest(request.After, request.Before, request.Size), order => order.Ascending(p => p.Name),
            p => new ProductView(p.Id, p.Name, p.Variants.OrderBy(v => v.Position).Select(v => new VariantView(v.Sku, v.Name, v.Price, v.InStock)).ToList()), ct);
    }
}

/// <summary>Who discontinued what comes from <c>[Auditable]</c>.</summary>
[Feature]
public static partial class ListDiscontinuedProducts
{
    [Get("/products/discontinued"), Authorize<IsManager>]
    public sealed record Request(string? After = null, string? Before = null, int Size = 20);

    public sealed record Item(ProductId Id, ProductName Name, DateTimeOffset At, string? By);

    [Handle]
    private static Task<Answer<Page<Item>>> Handle(Request request, IQueryable<ProductRow> products, CancellationToken ct) =>
        products.IncludeHidden().InState<Product.Discontinued>().ToPageAsync(new PageRequest(request.After, request.Before, request.Size),
            p => new Item(p.Id, p.Name, p.UpdatedAt, p.UpdatedBy), ct);
}

[Feature]
public static partial class ListMovements
{
    [Get("/products/{id}/movements"), Authorize<IsManager>]
    public sealed record Request(ProductId Id, string? After = null, string? Before = null, int Size = 20);

    public sealed record Item(Sku Sku, MovementKind Kind, int Change, int InStock, DateTimeOffset At);

    [Handle]
    private static Task<Answer<Page<Item>>> Handle(Request request, IQueryable<ProductRow> products, CancellationToken ct) =>
        products.IncludeHidden().Where(p => p.Id == request.Id).SelectMany(p => p.Movements)
            .ToPageAsync(new PageRequest(request.After, request.Before, request.Size), m => new Item(m.Sku, m.Kind, m.Change, m.InStock, m.At), ct);
}

/// <summary>Every morning at six.</summary>
[Feature]
public static partial class ReportLowStock
{
    private const int Low = 5;

    [Job(Cron = "0 6 * * *")]
    public sealed partial record Input;

    [Handle]
    private static async Task Handle(Input input, IQueryable<ProductRow> products, ILogger<CatalogModule> logger, CancellationToken ct)
    {
        foreach (var sku in await products.SelectMany(p => p.Variants).Where(v => v.InStock < Low).OrderBy(v => v.Sku).Select(v => v.Sku).Take(100).ToListAsync(ct))
            logger.LogWarning("There are fewer than {Low} of {Sku} left", Low, sku);
    }
}
