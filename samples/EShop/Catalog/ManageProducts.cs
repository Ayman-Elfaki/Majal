using System.Linq.Expressions;
using EShop.Shared;

namespace EShop.Catalog;

[Post<IsManager>("/products")]
public static partial class AddProduct
{
    public sealed record Request(ProductName Name);

    [Handle]
    private static Decision<Product.Listed> Handle(Request request) => Product.Create(request.Name);
}

/// <summary>A SKU is one thing in the whole shop, so no other product may have it.</summary>
public sealed record OtherWithSku(ProductId Id, Sku Sku) : ISpecification<ProductRow>
{
    public Expression<Func<ProductRow, bool>> Where => row => row.Id != Id && row.Variants.Any(v => v.Sku == Sku);
}

[Post<IsManager>("/products/{id}/variants")]
public static partial class AddVariant
{
    public sealed record Request(ProductId Id, Sku Sku, ProductName Name, Money Price);

    [Handle]
    private static Decision<Product.Listed> Handle(Request request, [Load] Product.Listed product, [Load<OtherWithSku>] Product? other) =>
        other is null
            ? product.AddVariant(request.Sku, request.Name, request.Price)
            : new Refused("sku_taken", $"Another product has the SKU {request.Sku}.", RefusalKind.Conflict);
}

[Post<IsManager>("/products/{id}/stock")]
public static partial class ReceiveStock
{
    public sealed record Request(ProductId Id, Sku Sku, Quantity Quantity);

    [Handle]
    private static Decision<Product.Listed> Handle(Request request, [Load] Product.Listed product, TimeProvider clock) =>
        product.Receive(request.Sku, request.Quantity, clock.GetUtcNow());
}

/// <summary>It disappears from every query, but stays where it is: <c>Discontinued</c> is a hidden state.</summary>
[Delete<IsManager>("/products/{id}")]
public static partial class DiscontinueProduct
{
    public sealed record Request(ProductId Id);

    [Handle]
    private static Decision<Product.Discontinued> Handle(Request request, [Load] Product.Listed product) => product.Discontinue();
}

[Post<IsManager>("/products/{id}/relist")]
public static partial class RelistProduct
{
    public sealed record Request(ProductId Id);

    [Handle]
    private static Decision<Product.Listed> Handle(Request request, [Load] Product.Discontinued product) => product.Relist();
}
