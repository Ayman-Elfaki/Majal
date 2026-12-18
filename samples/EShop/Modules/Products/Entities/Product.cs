using EShop.Modules.Categories.Entities;
using EShop.Modules.Products.ValueObjects;

namespace EShop.Modules.Products.Entities;

/// <summary>
/// Base catalog product. Uses the bare <c>[Aggregate]</c> form (which implies <c>[Entity]</c> and uses the default
/// <c>IDomainEvent</c> type) combined with <c>[SoftDeletable]</c>, <c>[Auditable]</c> and <c>[Sortable]</c>.
/// </summary>
[Aggregate]
[SoftDeletable, Auditable, Sortable, Cached("catalog", "products")]
public abstract partial class Product
{
    public uint StockQuantity { get; protected set; }
    public Money Price { get; protected init; }
    public ProductSku Sku { get; protected init; }
    public Category Category { get; protected init; } = null!;
    public ProductTags TagList { get; protected init; }

    public List<ProductTranslation> Translations { get; protected init; } = [];
}
