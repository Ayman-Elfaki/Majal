using EShop.Sales.Orders;
using EShop.Shared;

namespace EShop.Tests;

/// <summary>What an order decides. There is no test for paying a paid order: that does not compile.</summary>
public sealed class OrderTests
{
    private static readonly PaymentId Payment = PaymentId.New();

    [Fact]
    public void Placing_an_order_tells_what_was_ordered()
    {
        var placed = Given.When(() => Order.Place(Shop.Customer, Shop.Address, NonEmptyList.Of(Shop.Line)));

        placed.Raised(new OrderPlaced(placed.State.Id, Shop.Customer, placed.State.Lines, Money.Create(10m)));
    }

    [Fact]
    public void The_right_amount_pays_it() =>
        Assert.Equal(new Payment(Payment, Money.Create(10m), Shop.Now), Open().When(order => order.Pay(Payment, Money.Create(10m), Shop.Now)).State.Payment);

    [Fact]
    public void Another_amount_does_not() => Open().When(order => order.Pay(Payment, Money.Create(9m), Shop.Now)).Refused("wrong_amount");

    [Fact]
    public void An_order_has_room_for_fifty_lines()
    {
        var full = Enumerable.Range(1, Order.MaxLines - 1).Aggregate(Open(), (order, _) => order.And(o => o.AddLine(Shop.Line)));

        full.When(order => order.AddLine(Shop.Line)).Refused("order_full");
    }

    private static Given<Order.Open> Open() => Given.That(Order.Place(Shop.Customer, Shop.Address, NonEmptyList.Of(Shop.Line)));
}
