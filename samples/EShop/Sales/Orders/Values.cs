namespace EShop.Sales.Orders;

[Id]
public readonly partial record struct OrderId;

[Id]
public readonly partial record struct PaymentId;

[ValueObject<string>]
public sealed partial record Sku
{
    [Normalize]
    private static string Clean(string value) => value.Trim().ToUpperInvariant();

    [Rule]
    private static Refused? HasLength(string value) =>
        value.Length is >= 3 and <= 20 ? null : new Refused("sku_length", "A SKU has 3 to 20 characters.");
}

[ValueObject<int>]
public sealed partial record Quantity
{
    [Rule]
    private static Refused? InRange(int value) =>
        value is >= 1 and <= 999 ? null : new Refused("quantity_range", "A quantity is from 1 to 999.");
}

[ValueObject<decimal>]
public sealed partial record Money
{
    [Rule]
    private static Refused? NotNegative(decimal value) =>
        value >= 0 ? null : new Refused("money_negative", "An amount cannot be negative.");
}

public sealed record OrderLine(Sku Sku, Quantity Quantity, Money Price);

public sealed record Address(string Street, string City);

public sealed record Payment(PaymentId Id, Money Amount, DateTimeOffset At);
