using System.Text.Json.Serialization;
using EShop.Modules.Orders.Entities;
using EShop.Persistence;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.Http;
using Money = EShop.Modules.Products.ValueObjects.Money;
using Order = EShop.Modules.Orders.Entities.Order;
using OrderLine = EShop.Modules.Orders.Entities.OrderLine;
using PaymentMethod = EShop.Modules.Orders.Entities.PaymentMethod;
using Product = EShop.Modules.Products.Entities.Product;

namespace EShop.Modules.Orders.Endpoints;

/// <summary>Place a new order.</summary>
public static class PlaceOrderCommand
{
    [JsonPolymorphic]
    [JsonDerivedType(typeof(CreditCardPaymentDto), "creditCardPayment")]
    [JsonDerivedType(typeof(PayPalPaymentDto), "payPalPayment")]
    public abstract record PaymentMethodDto
    {
        public abstract PaymentMethod ToEntity();
    }

    public sealed record CreditCardPaymentDto(string CardholderName, string Last4Digits) : PaymentMethodDto
    {
        public override PaymentMethod ToEntity() => CreditCardPayment.Create(CardholderName, Last4Digits);
    }

    public sealed record PayPalPaymentDto(string PayerEmail) : PaymentMethodDto
    {
        public override PaymentMethod ToEntity() => PayPalPayment.Create(PayerEmail);
    }

    public sealed record OrderLineDto(Guid ProductId, uint Quantity, decimal AmountUnitPrice, string CurrencyUnitPrice)
    {
        public OrderLine ToEntity(Product product) =>
            OrderLine.Create(product, Quantity, Money.Create(AmountUnitPrice, CurrencyUnitPrice));
    }

    public sealed record OrderDto(Guid CustomerId, IReadOnlyList<OrderLineDto> Lines, PaymentMethodDto PaymentMethod)
    {
        public Order ToEntity(Customers.Entities.Customer customer, IReadOnlyList<OrderLine> lines, DateTimeOffset placedAt) =>
            Order.Create(customer, lines, PaymentMethod.ToEntity(), placedAt);
    }

    public class ResponseDto
    {
        public Guid Id { get; set; }
    }

    public class Validator : AbstractValidator<OrderDto>
    {
        public Validator()
        {
            RuleFor(o => o.Lines).NotEmpty();
            RuleForEach(o => o.Lines).ChildRules(l =>
            {
                l.RuleFor(x => x.Quantity).GreaterThan(0u);
                l.RuleFor(x => x.AmountUnitPrice).GreaterThan(0);
                l.RuleFor(x => x.CurrencyUnitPrice).Length(3);
            });
        }
    }

    [Tags("Orders")]
    [WolverinePost("/orders")]
    public static async Task<IResult> Place(OrderDto dto, [FromServices] EShopDbContext db,
        [FromServices] IMessageBus bus, [FromServices] TimeProvider clock, CancellationToken ct)
    {
        var customer = await db.Customers.FindAsync([dto.CustomerId], ct);
        if (customer is null) return Results.NotFound($"Customer '{dto.CustomerId}' not found.");

        var productIds = dto.Lines.Select(l => l.ProductId).Distinct().ToArray();
        var products = await db.Products
            .Where(p => ((IEnumerable<Guid>)productIds).Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);

        if (products.Count != productIds.Length) return Results.NotFound("One or more products were not found.");

        var lines = dto.Lines.Select(line => line.ToEntity(products[line.ProductId])).ToList();
        var order = dto.ToEntity(customer, lines, clock.GetUtcNow());

        await db.EnsureReferencesExistAsync(order, ct);

        db.Orders.Add(order);

        // OrderPlaced is handled twice: CountCustomerOrders reacts inside the save below, and Wolverine's
        // OrderPlacedHandler gets it once the save is committed. AfterCommit drops the publish if the save fails.
        db.AfterCommit(async _ =>
        {
            foreach (var domainEvent in order.DequeueDomainEvents()) await bus.PublishAsync(domainEvent);
        });
        await db.SaveChangesAsync(ct);

        return Results.Ok(new ResponseDto { Id = order.Id });
    }
}
