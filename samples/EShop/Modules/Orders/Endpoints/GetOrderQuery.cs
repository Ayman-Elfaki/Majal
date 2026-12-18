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
            null => throw new InvalidOperationException("The order has no payment method."),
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
        // TryGetAsync returns the miss as a value (an Outcome<Order> union) instead of throwing NotFoundException, and
        // the switch must name every case. GetAsync with DomainExceptionHandler gives the same 404 through an exception.
        var outcome = await db.Orders
            .AsNoTracking()
            .Include(o => o.LineItems)
            .TryGetAsync(id, ct);

        return outcome switch
        {
            Order order => Results.Ok(new ResponseDto
            {
                Id = order.Id,
                LineIds = order.LineItems.Select(l => l.Id),
                Status = order.Status,
                NextStates = order.Status.NextStates(),
                Version = order.Version,
                Timeline = order.Timeline,
                Order = OrderDto.FromEntity(order)
            }),
            NotFoundError missing => Results.Problem(statusCode: 404, title: $"{missing.Resource} '{missing.Key}' was not found.",
                extensions: new Dictionary<string, object?> { ["code"] = "not_found" }),
            DomainError error => Results.Problem(statusCode: 422, title: error.Message,
                extensions: new Dictionary<string, object?> { ["code"] = error.Code }),
            null => throw new InvalidOperationException("TryGetAsync always returns an order or an error."),
        };
    }

    /// <summary>
    /// Reads an order owned by <paramref name="customerId"/> using <c>GetOwnedAsync</c>.
    /// Orders belonging to another customer throw <see cref="NotFoundException"/> (404),
    /// so callers cannot distinguish missing orders from another customer's.
    /// </summary>
    [Tags("Orders")]
    [WolverineGet("/customers/{customerId:guid}/orders/{orderId:guid}")]
    public static async Task<IResult> GetOwned(
        Guid customerId,
        Guid orderId,
        [FromServices] EShopDbContext db,
        CancellationToken ct)
    {
        var order = await db.Orders
            .AsNoTracking()
            .Include(o => o.LineItems)
            .GetOwnedAsync(customerId, orderId, ct);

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
