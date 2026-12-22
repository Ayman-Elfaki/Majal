using EShop.Shared;

namespace EShop.Catalog;

[Feature]
public static partial class AddProduct
{
    [Post("/products"), Authorize<IsManager>]
    public sealed record Request(ProductName Name);

    [Handle]
    private static Decision<Product.Listed> Handle(Request request) => Product.Create(request.Name);
}

[Feature]
public static partial class AddVariant
{
    [Post("/products/{id}/variants"), Authorize<IsManager>]
    public sealed record Request(ProductId Id, Sku Sku, ProductName Name, Money Price);

    [Handle]
    private static async Task<Decision<Product.Listed>> Handle(Request request, [Load] Product.Listed product, IRepository<Product, ProductId, ProductRow> products, CancellationToken ct) =>
        await products.FindAsync(row => row.Id != request.Id && row.Variants.Any(v => v.Sku == request.Sku), ct) is null
            ? product.AddVariant(request.Sku, request.Name, request.Price)
            : new Refused("sku_taken", $"Another product has the SKU {request.Sku}.", RefusalKind.Conflict);
}

[Feature]
public static partial class ReceiveStock
{
    [Post("/products/{id}/stock"), Authorize<IsManager>]
    public sealed record Request(ProductId Id, Sku Sku, Quantity Quantity);

    [Handle]
    private static Decision<Product.Listed> Handle(Request request, [Load] Product.Listed product, TimeProvider clock) =>
        product.Receive(request.Sku, request.Quantity, clock.GetUtcNow());
}

/// <summary>It disappears from every query, but stays where it is: <c>Discontinued</c> is a hidden state.</summary>
[Feature]
public static partial class DiscontinueProduct
{
    [Delete("/products/{id}"), Authorize<IsManager>]
    public sealed record Request(ProductId Id);

    [Handle]
    private static Decision<Product.Discontinued> Handle(Request request, [Load] Product.Listed product) => product.Discontinue();
}

[Feature]
public static partial class RelistProduct
{
    [Post("/products/{id}/relist"), Authorize<IsManager>]
    public sealed record Request(ProductId Id);

    [Handle]
    private static Decision<Product.Listed> Handle(Request request, [Load] Product.Discontinued product) => product.Relist();
}
