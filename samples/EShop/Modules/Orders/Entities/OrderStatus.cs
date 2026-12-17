namespace EShop.Modules.Orders.Entities;

/// <summary>
/// Where an order is in its lifecycle. <c>[StateMachine]</c> generates <c>OrderStatusTransitions</c>
/// (<c>TransitionTo</c>, <c>CanTransitionTo</c>, <c>NextStates</c>, <c>IsFinal</c>) from the <c>[TransitionsTo]</c>
/// attributes, so <see cref="Order"/> never hand-writes which moves are allowed.
/// </summary>
[StateMachine]
public enum OrderStatus
{
    [TransitionsTo(OrderStatus.Paid, OrderStatus.Canceled)]
    Placed,

    [TransitionsTo(OrderStatus.Shipped, OrderStatus.Canceled)]
    Paid,

    [TransitionsTo(OrderStatus.Delivered)]
    Shipped,

    Delivered,

    Canceled
}
