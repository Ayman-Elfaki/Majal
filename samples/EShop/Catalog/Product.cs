using EShop.Shared;

namespace EShop.Catalog;

[Id, Exposed]
public readonly partial record struct ProductId;

[Id]
public readonly partial record struct VariantId;

[Id]
public readonly partial record struct MovementId;

[ValueObject<string>]
public sealed partial record ProductName
{
    [Normalize]
    private static string Trim(string value) => value.Trim();

    [Rule]
    private static Refused? HasLength(string value) => value.Length is > 0 and <= 100 ? null : new Refused("name_length", "A name has 1 to 100 characters.");
}

/// <summary>One of the forms a product comes in, with a price and a stock of its own.</summary>
[Entity]
public sealed partial record Variant(VariantId Id, Sku Sku, ProductName Name, Money Price, int InStock)
{
    [Invariant]
    private Refused? HasEnough() => InStock >= 0 ? null : new Refused("out_of_stock", $"There is not enough of {Sku} left.");
}

public enum MovementKind
{
    Received,
    Sold,
    Returned,
}

[Entity]
public sealed partial record StockMovement(MovementId Id, Sku Sku, MovementKind Kind, int Change, int InStock, DateTimeOffset At);

/// <summary>A product with its variants. Discontinued it is gone from the shop, but what was sold can still come back.</summary>
[Aggregate(Auditable = true)]
public closed partial record Product
{
    public const int MaxVariants = 20;

    public ProductId Id { get; private init; }

    public ProductName Name { get; private init; }

    /// <summary>A handful, so they are loaded and saved with the product.</summary>
    public EntityList<Variant> Variants { get; private init; }

    /// <summary>Any number, so they are only ever added. Query <see cref="StockMovementRow"/> to read them.</summary>
    public AppendOnly<StockMovement> Movements { get; private init; }

    [Factory]
    public static Decision<Listed> Create(ProductName name) => Start.Listed(ProductId.New(), name, [], AppendOnly<StockMovement>.None);

    [Transition]
    public Decision<Product> PutBack(Sku sku, Quantity quantity, DateTimeOffset now) => Move(sku, MovementKind.Returned, quantity.Value, now) is { } moved
        ? Stay(moved)
        : Refuse("sku_unknown", $"This product has no variant {sku}.");

    [Invariant]
    private Refused? HasRoom() => Variants.Count > MaxVariants ? Refuse("too_many_variants", $"A product has at most {MaxVariants} variants.") : null;

    [Invariant]
    private Refused? HasDistinctSkus() => Variants.DistinctBy(v => v.Sku).Count() < Variants.Count ? Refuse("sku_taken", "Two variants cannot have one SKU.") : null;

    private Product? Move(Sku sku, MovementKind kind, int change, DateTimeOffset now)
    {
        if (Variants.FirstOrDefault(v => v.Sku == sku) is not { } variant) return null;
        var moved = variant with { InStock = variant.InStock + change };
        return this with { Variants = Variants.Put(moved), Movements = Movements.Add(new StockMovement(MovementId.New(), sku, kind, change, moved.InStock, now)) };
    }

    [State("listed")]
    public sealed partial record Listed : Product
    {
        [Transition]
        public Decision<Listed> AddVariant(Sku sku, ProductName name, Money price) => Stay(this with { Variants = Variants.Add(new Variant(VariantId.New(), sku, name, price, 0)) });

        [Transition]
        public Decision<Listed> Receive(Sku sku, Quantity quantity, DateTimeOffset now) => Moved(sku, MovementKind.Received, quantity.Value, now);

        [Transition]
        public Decision<Listed> Take(Sku sku, Quantity quantity, DateTimeOffset now) => Moved(sku, MovementKind.Sold, -quantity.Value, now);

        [Transition]
        public Decision<Discontinued> Discontinue() => Become.Discontinued();

        private Decision<Listed> Moved(Sku sku, MovementKind kind, int change, DateTimeOffset now) => Move(sku, kind, change, now) is Listed moved
            ? Stay(moved)
            : Refuse("sku_unknown", $"This product has no variant {sku}.");
    }

    [State("discontinued", Hidden = true)]
    public sealed partial record Discontinued : Product
    {
        [Transition]
        public Decision<Listed> Relist() => Become.Listed();
    }
}
