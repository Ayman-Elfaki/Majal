using System.Linq.Expressions;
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

/// <summary>A SKU is one thing in the whole shop, so no other product may have it.</summary>
public sealed record OtherWithSku(ProductId Id, Sku Sku) : ISpecification<ProductRow>
{
    public Expression<Func<ProductRow, bool>> Where => row => row.Id != Id && row.Variants.Any(v => v.Sku == Sku);
}

[Feature]
public static partial class AddVariant
{
    [Post("/products/{id}/variants"), Authorize<IsManager>]
    public sealed record Request(ProductId Id, Sku Sku, ProductName Name, Money Price);

    [Handle]
    private static Decision<Product.Listed> Handle(Request request, [Load] Product.Listed product, [Load<OtherWithSku>] Product? other) =>
        other is null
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
