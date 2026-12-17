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

namespace EShop.Modules.Orders.Endpoints;

/// <summary>
/// Place a new order. <c>PaymentMethod</c> is abstract with two derived factory methods (see
/// <see cref="CreditCardPayment"/>/<see cref="PayPalPayment"/>),
/// so it becomes a polymorphic nested <c>PaymentMethodDto</c> here, and the unit price uses a reversed flatten, which
/// applies to the nested <c>OrderLineDto</c> too (<c>AmountUnitPrice</c>/<c>CurrencyUnitPrice</c>). Both nested DTOs
/// are generated next to <c>OrderDto</c>, inside <see cref="PlaceOrderCommand"/>.
/// </summary>
public partial record PlaceOrderCommand
{
    [DtoFor<Order>(Directions = MapDirection.ToEntity)]
    [DtoFlatten<Money>(IsReversed = true)]
    [DtoIgnore("PlacedAt")] // the server's clock sets it, not the client
    public partial record OrderDto;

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

        // An OrderLine needs its Product, which the DTO only carries as ProductId, so the generated
        // OrderLineDto.ToEntity(Product) and OrderDto.ToEntity(Customer, lines, placedAt) take what the DTOs can't
        // supply as parameters. The polymorphic PaymentMethod is rebuilt by the DTO itself.
        var lines = dto.Lines.Select(line => line.ToEntity(products[line.ProductId])).ToList();
        var order = dto.ToEntity(customer, lines, clock.GetUtcNow());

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