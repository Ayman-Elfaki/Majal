using System.Text.Json.Serialization;
using EShop.Modules.Orders.Entities;
using EShop.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Wolverine.Http;

namespace EShop.Modules.Orders.Endpoints;

/// <summary>Lists all orders, newest first.</summary>
public static class ListOrdersQuery
{
    public sealed record MoneyDto(decimal Amount, string Currency);

    [JsonPolymorphic]
    [JsonDerivedType(typeof(CreditCardPaymentDto), "creditCardPayment")]
    [JsonDerivedType(typeof(PayPalPaymentDto), "payPalPayment")]
    public abstract record PaymentMethodDto
    {
        public static PaymentMethodDto FromEntity(PaymentMethod payment) => payment switch
        {
            CreditCardPayment cc => new CreditCardPaymentDto(cc.CardholderName, cc.Last4Digits),
            PayPalPayment pp => new PayPalPaymentDto(pp.PayerEmail),
            _ => throw new InvalidOperationException($"Unknown payment method type: {payment.GetType().Name}")
        };
    }

    public sealed record CreditCardPaymentDto(string CardholderName, string Last4Digits) : PaymentMethodDto;

    public sealed record PayPalPaymentDto(string PayerEmail) : PaymentMethodDto;

    public sealed record OrderLineDto(Guid ProductId, uint Quantity, MoneyDto UnitPrice);

    public sealed record OrderDto(
        Guid Id,
        DateTimeOffset CreatedAt,
        Guid CustomerId,
        IReadOnlyList<OrderLineDto> Lines,
        PaymentMethodDto PaymentMethod)
    {
        public static OrderDto FromEntity(Order order) => new(
            order.Id,
            order.CreatedAt,
            order.CustomerId,
            order.LineItems.Select(l => new OrderLineDto(l.ProductId, l.Quantity, new MoneyDto(l.UnitPrice.Amount, l.UnitPrice.Currency))).ToList(),
            PaymentMethodDto.FromEntity(order.Payment));
    }

    public class ResponseDto
    {
        public Guid Id { get; set; }
        public IEnumerable<Guid> LineIds { get; set; } = [];
        public DateTimeOffset CreatedAt { get; set; }
        public OrderStatus Status { get; set; }
        public required OrderDto Order { get; set; }
    }

    [Tags("Orders")]
    [WolverineGet("/orders")]
    public static async Task<IResult> List([FromServices] EShopDbContext db, CancellationToken ct)
    {
        var orders = await db.Orders.Include(o => o.LineItems).Include(o => o.Payment).ToListAsync(ct);

        var results = orders.OrderByDescending(o => o.CreatedAt).Select(o => new ResponseDto
        {
            Id = o.Id,
            CreatedAt = o.CreatedAt,
            Status = o.Status,
            LineIds = o.LineItems.Select(l => l.Id),
            Order = OrderDto.FromEntity(o)
        });

        return Results.Ok(results);
    }
}
