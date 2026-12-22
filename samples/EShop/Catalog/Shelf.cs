using EShop.Shared;
using Microsoft.EntityFrameworkCore;

namespace EShop.Catalog;

/// <summary>What a SKU stands for today. An order keeps a copy, so later prices do not change it.</summary>
[Exposed]
public sealed record Offer(ProductId Product, Sku Sku, string Name, Money Price);

/// <summary>Some of a variant.</summary>
[Exposed]
public sealed record Goods(ProductId Product, Sku Sku, Quantity Quantity);

/// <summary>What other modules can do with the catalog. They never see a product, so it can change without them.</summary>
[Service, Exposed]
public sealed class Shelf(IRepository<Product, ProductId> products, IQueryable<ProductRow> rows, TimeProvider clock)
{
    public async Task<IReadOnlyDictionary<Sku, Offer>> OffersAsync(IEnumerable<Sku> skus, CancellationToken cancellationToken)
    {
        Sku[] wanted = [.. skus];
        return await rows.SelectMany(p => p.Variants, (p, v) => new { p.Id, Product = p.Name, v.Sku, v.Name, v.Price }).Where(v => wanted.Contains(v.Sku))
            .Select(v => new Offer(v.Id, v.Sku, v.Product.Value + ", " + v.Name.Value, v.Price))
            .ToDictionaryAsync(o => o.Sku, cancellationToken);
    }

    /// <summary>Takes the goods off the shelf, or says why not. The caller's commit decides whether it counts.</summary>
    public async Task<Refused?> TakeAsync(IEnumerable<Goods> goods, CancellationToken cancellationToken)
    {
        foreach (var (id, sku, quantity) in goods)
        {
            if (await products.FindAsync(id, cancellationToken) is not Product.Listed product) return new Refused("sku_unknown", $"We do not sell {sku} any more.");
            if (!products.Save(product.Take(sku, quantity, clock.GetUtcNow())).IsAccepted(out _, out var refusal)) return refusal;
        }

        return null;
    }

    /// <summary>Puts goods back, also of a product that is not sold any more.</summary>
    public async Task<Refused?> PutBackAsync(IEnumerable<Goods> goods, CancellationToken cancellationToken)
    {
        foreach (var (id, sku, quantity) in goods)
        {
            if (await products.FindAsync(id, cancellationToken) is not { } product) return new Refused("sku_unknown", $"There is no {sku}.");
            if (!products.Save(product.PutBack(sku, quantity, clock.GetUtcNow())).IsAccepted(out _, out var refusal)) return refusal;
        }

        return null;
    }
}

/// <summary>The rows are ordinary EF Core entities, so what they need beyond the conventions is said as usual.</summary>
internal sealed class VariantConfiguration : IEntityTypeConfiguration<VariantRow>
{
    public void Configure(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<VariantRow> builder) => builder.HasIndex(v => v.Sku).IsUnique();
}
