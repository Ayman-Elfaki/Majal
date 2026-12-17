using EShop.Modules.Orders.Entities;
using EShop.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Wolverine.Http;

namespace EShop.Modules.Orders.Endpoints;

/// <summary>
/// Lists all orders, newest first, reusing <see cref="GetOrderQuery.OrderDto"/> and its nested polymorphic
/// payment DTOs rather than declaring a second <c>[DtoFor&lt;Order&gt;]</c>.
/// </summary>
public partial class ListOrdersQuery
{
    [DtoFor<Order>]
    [DtoInclude(nameof(Order.Id), nameof(Order.CreatedAt))]
    [DtoIgnore("PlacedAt")] // a factory parameter with no property; CreatedAt is the same moment
    [DtoMember("Lines", MapFrom = "LineItems")]
    [DtoMember("PaymentMethod", MapFrom = "Payment")]
    public partial class OrderDto;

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