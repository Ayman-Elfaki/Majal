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
    [ScopeKey(Filtered = false)]
    public Guid CustomerId { get; private init; }

    public OrderStatus Status { get; private set; }

    [Encapsulated]
    public partial IReadOnlyList<OrderLine> LineItems { get; }

    public PaymentMethod Payment { get; private init; }

    public static Order Create(Customer customer, IReadOnlyList<OrderLine> lines, PaymentMethod paymentMethod,
        DateTimeOffset placedAt)
    {
        var total = Money.Create(lines.Sum(l => l.UnitPrice.Amount * l.Quantity), lines[0].UnitPrice.Currency);

        var order = new Order
        {
            CustomerId = customer.Id,
            Payment = paymentMethod
        };
        order._lineItems.AddRange(lines);

        // An Actor keeps the customer's id beside their name, so the step still matches them after a rename.
        order.Log(placedAt, "placed", Actor.Of((string)customer.Name, customer.Id));
        order.Raise(new OrderPlaced(order.Id, customer.Id, total));
        return order;
    }

    /// <summary>Adds a line to the order and calls <c>Touch()</c> so the aggregate version bumps and invariants run.</summary>
    public void AddLine(OrderLine line)
    {
        _lineItems.Add(line);
        Touch();
    }

    /// <summary>
    /// The rules every saved order keeps, whichever method changed it. Majal's EF Core integration runs this on save,
    /// after the domain event reactions and before anything is written.
    /// </summary>
    partial void EnsureInvariants()
    {
        Guard.Against(LineItems.Count == 0, "An order needs at least one line.", "order_without_lines");
        Guard.Against(LineItems.Any(l => l.Quantity == 0), "Every order line needs a positive quantity.", "order_line_quantity");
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