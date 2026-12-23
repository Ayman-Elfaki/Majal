using EShop.Catalog;
using EShop.Shared;

namespace EShop.Sales.Orders;

[Id, Exposed]
public readonly partial record struct OrderId;

[Id, Exposed]
public readonly partial record struct PaymentId;

/// <summary>What was ordered, at the price it had then.</summary>
public sealed record OrderLine(ProductId Product, Sku Sku, string Name, Quantity Quantity, Money Price);

public sealed record Address(string Street, string City);

public sealed record Payment(PaymentId Id, Money Amount, DateTimeOffset At);
