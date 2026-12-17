using EShop.Modules.Customers.Entities;
using EShop.Modules.Orders.Events;
using EShop.Modules.Products.ValueObjects;

namespace EShop.Modules.Orders.Entities;

/// <summary>
/// Order aggregate root. Lets the generator add its own <c>Id</c> property (contrast with
/// <see cref="Customer"/>, which pre-declares its own) and actually raises a domain event that a reaction handles in the
/// same save and the endpoint publishes after the commit, unlike <see cref="Products.Entities.Product"/>'s bare, unused
/// <c>[Aggregate]</c> declaration. Its <see cref="Status"/> is a generated state machine, and <c>[Timeline]</c> keeps
/// the history of status changes in one JSON column.
/// </summary>
[Entity<Guid>(GenerateForeignKeys = false)]
[Aggregate<OrderEvent>]
[Auditable]
[Timeline]
public partial class Order
{
    /// <summary>The customer who placed the order, by id: <c>[References]</c> indexes it without a foreign key.</summary>
    [References<Customer>]
    public Guid CustomerId { get; private init; }

    public OrderStatus Status { get; private set; }

    /// <summary>
    /// Named differently from the "lines" factory parameter for the same reason as <see cref="Payment"/>:
    /// <see cref="OrderLine"/>'s product ID is supplied by the order line entity (it
    /// references <see cref="Products.Entities.Product"/> by aggregate reference, which isn't
    /// a readable property here), so a matching name would make the generator try a nested-collection
    /// forwarding call that can't supply it.
    /// </summary>
    public List<OrderLine> LineItems { get; private init; } = [];

    /// <summary>
    /// Named differently from the "paymentMethod" factory parameter on purpose: <see cref="PaymentMethod"/>
    /// is an abstract polymorphic type, so a property matching the
    /// parameter name would make the DTO generator try (and fail) to auto-convert it. This naming makes
    /// the parameter fall back to the generator's explicit "supplied argument" path instead.
    /// </summary>
    public PaymentMethod Payment { get; private init; } = null!;

    public static Order Create(Customer customer, IReadOnlyList<OrderLine> lines, PaymentMethod paymentMethod,
        DateTimeOffset placedAt)
    {
        var total = Money.Create(lines.Sum(l => l.UnitPrice.Amount * l.Quantity), lines[0].UnitPrice.Currency);

        var order = new Order
        {
            CustomerId = customer.Id,
            LineItems = [.. lines],
            Payment = paymentMethod
        };

        // An Actor keeps the customer's id beside their name, so the step still matches them after a rename.
        order.Log(placedAt, "placed", Actor<Guid>.Of((string)customer.Name, customer.Id));
        order.Raise(new OrderPlaced(order.Id, customer.Id, total));
        return order;
    }

    /// <summary>
    /// Moves the order to <paramref name="target"/>. The generated <c>TransitionTo</c> throws a
    /// <see cref="DomainException"/> (code <c>invalid_order_status_transition</c>) for a move the enum doesn't declare,
    /// and allows staying put, so repeating a request is harmless and logs nothing.
    /// </summary>
    public void ChangeStatus(OrderStatus target, DateTimeOffset at, string? note)
    {
        if (Status == target) return;

        Status = Status.TransitionTo(target);
        Log(at, target.ToString().ToLowerInvariant(), Guard.Optional(note));
    }
}