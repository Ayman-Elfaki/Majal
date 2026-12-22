using EShop.Catalog;
using EShop.Shared;
using Microsoft.EntityFrameworkCore;

namespace EShop;

/// <summary>A few products to look at.</summary>
internal static class Seed
{
    private static readonly (string Name, (string Sku, string Name, decimal Price, int Stock)[] Variants)[] Products =
    [
        ("Sudanese coffee", [("COFFEE-250", "250 g", 8.50m, 40), ("COFFEE-1K", "1 kg", 29m, 12)]),
        ("Hibiscus tea", [("KARKADE-100", "100 g", 4.20m, 60)]),
        ("Jebena", [("JEBENA-S", "Small", 24m, 6), ("JEBENA-L", "Large", 36m, 3)]),
    ];

    public static async Task AddAsync(IServiceProvider services)
    {
        // Outside a feature there is no caller, so the application itself acts.
        services.ActAsSystem();
        if (await services.GetRequiredService<IQueryable<ProductRow>>().IncludeHidden().AnyAsync()) return;

        var (products, now) = (services.GetRequiredService<IRepository<Product, ProductId>>(), services.GetRequiredService<TimeProvider>().GetUtcNow());
        foreach (var (name, variants) in Products)
        {
            var product = Product.Create(ProductName.Create(name));
            foreach (var (sku, form, price, stock) in variants)
            {
                product = product.Then(p => p.AddVariant(Sku.Create(sku), ProductName.Create(form), Money.Create(price)))
                    .Then(p => p.Receive(Sku.Create(sku), Quantity.Create(stock), now));
            }

            products.Save(product).StateOrThrow();
        }

        if (await services.GetRequiredService<IUnitOfWork>().CommitAsync() is { } refusal) throw new InvalidOperationException(refusal.Message);
    }
}
