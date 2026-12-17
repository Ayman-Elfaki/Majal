using EShop.Modules.Orders.Entities;
using EShop.Modules.Products.ValueObjects;
using EShop.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Wolverine.Http;

namespace EShop.Modules.Orders.Endpoints;

/// <summary>Reads back a placed order.</summary>
public partial record GetOrderQuery
{
    [DtoFor<Order>]
    [DtoInclude(nameof(Order.Id), nameof(Order.CreatedAt))]
    [DtoIgnore("PlacedAt")] // a factory parameter with no property; CreatedAt is the same moment
    [DtoFlatten<Money>]
    [DtoMember("Lines", MapFrom = "LineItems")]
    [DtoMember("PaymentMethod", MapFrom = "Payment")]
    public partial record OrderDto;

    /// <summary>
    /// <c>Status</c>, <c>Version</c> and <c>Timeline</c> aren't factory parameters, so the DTO generator never sees them;
    /// they sit next to the generated DTO. <c>NextStates</c> comes from the generated <c>OrderStatusTransitions</c>.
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