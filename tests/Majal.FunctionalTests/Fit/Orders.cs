using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace Majal.FunctionalTests.Fit;

[Id]
public readonly partial record struct OrderId;

/// <summary>A sale at the front desk.</summary>
[Aggregate, Auditable]
public closed partial record Order
{
    public OrderId Id { get; private init; }

    [ScopeKey]
    public BranchId Branch { get; private init; }

    public CustomerId? Customer { get; private init; }

    public InvoiceId Invoice { get; private init; }

    public CouponId? Coupon { get; private init; }

    public EntityList<OrderItem> Items { get; private init; }

    public string? Notes { get; private init; }

    public Money Total => Money.Create(Items.Sum(i => i.UnitPrice.Value * i.Quantity));

    [Factory]
    public static Decision<Open> Place(BranchId branch, CustomerId? customer, InvoiceId invoice, CouponId? coupon, EntityList<OrderItem> items) =>
        Start.Open(OrderId.New(), branch, customer, invoice, coupon, items, null).Raise(o => new OrderPlaced(o.Id, o.Branch, coupon, customer, items));

    /// <summary>Whatever its state, staff can note something on it.</summary>
    [Transition]
    public Decision<Order> Note(string? notes) => Stay(this with { Notes = notes });

    [Transition]
    public Decision<Order> AssignCustomer(CustomerId customer) => Customer is { } own && own != customer
        ? Refuse("order_has_customer", "This order already has a customer.")
        : Stay(this with { Customer = customer });

    [Invariant]
    private Refused? HasItems() => Items.Count > 0 ? null : Refuse("order_empty", "An order needs at least one item.");

    [State("open")]
    public sealed partial record Open : Order
    {
        /// <summary>Adds, changes or, with quantity 0, removes an item.</summary>
        [Transition]
        public Decision<Open> SetItem(OrderItem item) => Stay(this with { Items = item.Quantity == 0 ? Items.Remove(item.Id) : Items.Put(item) });

        [Transition]
        public Decision<Paid> MarkPaid() => Become.Paid();

        [Transition]
        public Decision<Canceled> Cancel() => Become.Canceled().Raise(new OrderCanceled(Id, Branch, Items));
    }

    [State("paid")]
    public sealed partial record Paid : Order
    {
        [Transition]
        public Decision<Canceled> Cancel() => Become.Canceled().Raise(new OrderCanceled(Id, Branch, Items));
    }

    [State("canceled")]
    public sealed partial record Canceled : Order;
}

[Entity]
public sealed partial record OrderItem(ItemId Id, string Name, Money UnitPrice, int Quantity)
{
    [Invariant]
    private Refused? InRange() => Quantity is >= 0 and <= 1000 ? null : new Refused("item_quantity", "A quantity is from 0 to 1000.");
}

public sealed record OrderPlaced(OrderId Order, BranchId Branch, CouponId? Coupon, CustomerId? Customer, EntityList<OrderItem> Items) : IDomainEvent;

public sealed record OrderCanceled(OrderId Order, BranchId Branch, EntityList<OrderItem> Items) : IDomainEvent;

/// <summary>Only the customer of an order, or staff, may see it.</summary>
public sealed class OwnsOrder : IPolicy<Order>
{
    public bool Allows(ClaimsPrincipal user, Order order) =>
        user.IsInRole("staff") || order.Customer?.ToString() == user.FindFirstValue(ClaimTypes.NameIdentifier);
}

[Feature]
public static partial class NoteOrder
{
    [Put("/orders/{id}/notes"), Authorize<OwnsOrder>]
    public sealed record Request(OrderId Id, string? Notes);

    [Handle]
    private static Decision<Order> Handle(Request request, [Load] Order order) => order.Note(request.Notes);
}

[Feature]
public static partial class CancelOrder
{
    [Post("/orders/{id}/cancel"), Authorize<OwnsOrder>, Authorize<IsStaff>]
    public sealed record Request(OrderId Id);

    [Handle]
    private static Decision<Order.Canceled> Handle(Request request, [Load] Order.Open order) => order.Cancel();
}

/// <summary>Numbers invoices; somebody else's job, so a port.</summary>
public interface IInvoicing
{
    InvoiceId Next();
}

[Adapter<IInvoicing>(Singleton = true)]
public sealed class Invoicing : IInvoicing
{
    public InvoiceId Next() => InvoiceId.New();
}

[Feature]
public static partial class PlaceOrder
{
    [Post("/orders"), Authorize<IsStaff>]
    public sealed record Request(BranchId Branch, CustomerId? Customer, CouponId? Coupon, EntityList<OrderItem> Items);

    [Handle]
    private static Decision<Order.Open> Handle(Request request, IInvoicing invoicing) =>
        Order.Place(request.Branch, request.Customer, invoicing.Next(), request.Coupon, request.Items);
}

public sealed record OrderView(OrderId Id, string State, int Items, DateTimeOffset PlacedAt);

[Feature]
public static partial class ListOrders
{
    [Get("/orders"), Authorize<IsStaff>]
    public sealed record Request(string? After, string? Before, int Size = 20);

    [Handle]
    private static Task<Answer<Page<OrderView>>> Handle(Request request, IQueryable<OrderRow> orders, CancellationToken ct) =>
        orders.ToPageAsync(new PageRequest(request.After, request.Before, request.Size), o => o.Ascending(row => row.CreatedAt),
            row => new OrderView(row.Id, row.State, row.Items.Count, row.CreatedAt), ct);
}
