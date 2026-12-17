using System.Text.Json.Serialization;
using EShop.Modules.Orders.Entities;
using EShop.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Wolverine.Http;

namespace EShop.Modules.Orders.Endpoints;

/// <summary>Reads back a placed order.</summary>
public static class GetOrderQuery
{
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

    public sealed record OrderLineDto(Guid ProductId, uint Quantity, decimal UnitPriceAmount, string UnitPriceCurrency);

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
            order.LineItems.Select(l => new OrderLineDto(l.ProductId, l.Quantity, l.UnitPrice.Amount, l.UnitPrice.Currency)).ToList(),
            PaymentMethodDto.FromEntity(order.Payment));
    }

    /// <summary>
    /// Surfaces order status, state-machine <c>NextStates</c>, optimistic concurrency <c>Version</c>, and
    /// <c>Timeline</c> alongside the order summary.
    /// </summary>
    public class ResponseDto
    {
        public Guid Id { get; set; }
        public IEnumerable<Guid> LineIds { get; set; } = [];
        public OrderStatus Status { get; set; }
        public IReadOnlyList<OrderStatus> NextStates { get; set; } = [];
        public uint Version { get; set; }
        public IReadOnlyList<TimelineEntry> Timeline { get; set; } = [];
        public required OrderDto Order { get; set; }
    }

    [Tags("Orders")]
    [WolverineGet("/orders/{id:guid}")]
    public static async Task<IResult> Get(Guid id, [FromServices] EShopDbContext db, CancellationToken ct)
    {
        // GetAsync throws NotFoundException, which DomainExceptionHandler turns into a 404.
        var order = await db.Orders
            .AsNoTracking()
            .Include(o => o.Payment)
            .Include(o => o.LineItems)
            .GetAsync(id, ct);

        return Results.Ok(new ResponseDto
        {
            Id = order.Id,
            LineIds = order.LineItems.Select(l => l.Id),
            Status = order.Status,
            NextStates = order.Status.NextStates(),
            Version = order.Version,
            Timeline = order.Timeline,
            Order = OrderDto.FromEntity(order)
        });
    }
}
