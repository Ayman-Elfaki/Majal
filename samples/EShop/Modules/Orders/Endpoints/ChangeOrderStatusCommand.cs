using EShop.Modules.Orders.Entities;
using EShop.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Wolverine.Http;

namespace EShop.Modules.Orders.Endpoints;

/// <summary>
/// Moves an order along its status state machine. The caller sends back the <c>Version</c> it read, and
/// <c>AssertVersion</c> refuses the change (409) when someone else changed the order in between, instead of silently
/// overwriting their change. A move the state machine doesn't allow is a 422 with code
/// <c>invalid_order_status_transition</c>.
/// </summary>
public class ChangeOrderStatusCommand
{
    public record Request(OrderStatus Status, uint Version, string? Note);

    public record Response(OrderStatus Status, uint Version, IReadOnlyList<OrderStatus> NextStates);

    [Tags("Orders")]
    [WolverinePost("/orders/{id:guid}/status")]
    public static async Task<IResult> Change(Guid id, Request request, [FromServices] EShopDbContext db,
        [FromServices] TimeProvider clock, CancellationToken ct)
    {
        var order = await db.Orders.GetAsync(id, ct);

        db.AssertVersion(order, request.Version);
        order.ChangeStatus(request.Status, clock.GetUtcNow(), request.Note);
        await db.SaveChangesAsync(ct);

        return Results.Ok(new Response(order.Status, order.Version, order.Status.NextStates()));
    }
}
