namespace Majal.FunctionalTests;

[StateMachine]
public enum OrderStatus
{
    [TransitionsTo(OrderStatus.Paid, OrderStatus.Canceled)]
    Open,

    [TransitionsTo(OrderStatus.Canceled, OrderStatus.Refunded)]
    Paid,

    Canceled,

    Refunded,
}

public class StateMachineFunctionalTests
{
    [Theory]
    [InlineData(OrderStatus.Open, OrderStatus.Paid, true)]
    [InlineData(OrderStatus.Open, OrderStatus.Canceled, true)]
    [InlineData(OrderStatus.Paid, OrderStatus.Refunded, true)]
    [InlineData(OrderStatus.Open, OrderStatus.Refunded, false)]
    [InlineData(OrderStatus.Canceled, OrderStatus.Open, false)]
    [InlineData(OrderStatus.Paid, OrderStatus.Paid, false)]
    public void CanTransitionTo_FollowsTheDeclaredTransitions(OrderStatus from, OrderStatus to, bool allowed) =>
        Assert.Equal(allowed, from.CanTransitionTo(to));

    [Fact]
    public void TransitionTo_ReturnsTheTarget_AndAllowsStayingPut()
    {
        Assert.Equal(OrderStatus.Paid, OrderStatus.Open.TransitionTo(OrderStatus.Paid));
        Assert.Equal(OrderStatus.Canceled, OrderStatus.Canceled.TransitionTo(OrderStatus.Canceled));
    }

    [Fact]
    public void TransitionTo_ThrowsADomainException_WithACodeAndBothStates()
    {
        var error = Assert.Throws<DomainException>(() => OrderStatus.Canceled.TransitionTo(OrderStatus.Paid));

        Assert.Equal("invalid_order_status_transition", error.Code);
        Assert.Equal(OrderStatusTransitions.InvalidTransitionCode, error.Code);
        Assert.Equal("OrderStatus cannot change from Canceled to Paid.", error.Message);
        Assert.Equal("Canceled", error.Details!.GetType().GetProperty("From")!.GetValue(error.Details));
        Assert.Throws<DomainException>(() => OrderStatus.Refunded.EnsureCanTransitionTo(OrderStatus.Open));
    }

    [Fact]
    public void NextStates_AndIsFinal_DescribeTheGraph()
    {
        Assert.Equal([OrderStatus.Paid, OrderStatus.Canceled], OrderStatus.Open.NextStates());
        Assert.Empty(OrderStatus.Refunded.NextStates());
        Assert.True(OrderStatus.Canceled.IsFinal());
        Assert.False(OrderStatus.Paid.IsFinal());
    }
}
