namespace EShop.Sales.Orders;

/// <summary>Cancels an order that nobody paid for in time. One that is paid or cancelled by then refuses, and stays as it is.</summary>
[Feature]
public static partial class CancelUnpaidOrder
{
    public static readonly TimeSpan TimeToPay = TimeSpan.FromMinutes(30);

    [Job]
    public sealed partial record Input(OrderId Order);

    [Handle]
    private static Decision<Order.Cancelled> Handle(Input input, [Load] Order.Open order) => order.Cancel("It was not paid in time.");
}

/// <summary>Asks for that with every new order, in the same commit.</summary>
[Feature]
public static partial class LimitTimeToPay
{
    [Reacts<OrderPlaced>]
    private static void Handle(OrderPlaced placed, IJobs jobs) => jobs.Schedule(new CancelUnpaidOrder.Input(placed.Order), CancelUnpaidOrder.TimeToPay);
}
