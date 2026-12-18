namespace Majal.FunctionalTests;

public class AggregateFunctionalTests
{
    [Fact]
    public void Raise_QueuesEvents_UntilTheyAreDequeued()
    {
        var cart = Cart.Open();
        cart.AddItem("Laptop");

        Assert.Equal(2, cart.DomainEvents.Count);

        var events = cart.DequeueDomainEvents();

        Assert.IsType<CartOpened>(events[0]);
        Assert.Equal(new ItemAdded(cart.Id, "Laptop"), events[1]);
        Assert.Empty(cart.DomainEvents);
        Assert.Empty(cart.DequeueDomainEvents());
    }

    [Fact]
    public void Touch_IsConsumedOnce()
    {
        IAggregate cart = Cart.Open();

        Assert.False(cart.ConsumeTouched());

        ((Cart)cart).AddItem("Laptop");

        Assert.True(cart.ConsumeTouched());
        Assert.False(cart.ConsumeTouched());
    }

    [Fact]
    public void SavePlumbing_IsNotPartOfTheAggregatesOwnSurface()
    {
        var methods = typeof(Cart).GetMethods().Select(m => m.Name).ToHashSet();

        Assert.DoesNotContain(nameof(IAggregate.ConsumeTouched), methods);
        Assert.DoesNotContain(nameof(IAggregate.IncrementVersion), methods);
        Assert.DoesNotContain(nameof(IAggregate.EnsureInvariants), methods);
    }

    [Fact]
    public void EnsureInvariants_RunsTheAggregatesOwnRules()
    {
        var wallet = Wallet.Open();
        wallet.Spend(30);

        ((IAggregate)wallet).EnsureInvariants();

        wallet.Spend(100);

        var broken = Assert.Throws<DomainException>(() => ((IAggregate)wallet).EnsureInvariants());
        Assert.Equal("wallet_overdrawn", broken.Code);
    }

    [Fact]
    public void EnsureInvariants_DoesNothing_WhenTheAggregateDeclaresNoRules()
    {
        IAggregate cart = Cart.Open();

        cart.EnsureInvariants();
    }

    [Fact]
    public void Aggregate_DefaultsToIDomainEvent_AndStartsAtVersionZero()
    {
        var cart = Cart.Open();

        Assert.IsAssignableFrom<IAggregate<IDomainEvent>>(cart);
        Assert.Equal(0u, cart.Version);
    }

    [Fact]
    public void AggregateWithoutEntity_GetsEntityIdAndEquality_AndSupportsTraits()
    {
        var first = StandaloneAggregate.Create();
        var second = StandaloneAggregate.Create();

        Assert.IsAssignableFrom<IEntity<Guid>>(first);
        Assert.IsAssignableFrom<IAuditable>(first);
        Assert.NotEqual(Guid.Empty, first.Id);
        Assert.NotEqual(first, second);
        Assert.Equal(first, first);
    }
}

public sealed record CartOpened(Guid CartId) : IDomainEvent;

public sealed record ItemAdded(Guid CartId, string Item) : IDomainEvent;

[Entity, Aggregate]
public sealed partial class Cart
{
    private readonly List<string> _items = [];

    public IReadOnlyList<string> Items => _items;

    public static Cart Open()
    {
        var cart = new Cart();
        cart.Raise(new CartOpened(cart.Id));
        return cart;
    }

    public void AddItem(string item)
    {
        _items.Add(item);
        Touch();
        Raise(new ItemAdded(Id, item));
    }
}

/// <summary>An aggregate whose rule spans its methods: the balance never goes below zero, however it is spent.</summary>
[Aggregate]
public partial class Wallet
{
    public decimal Balance { get; private set; }

    public static Wallet Open() => new() { Balance = 100 };

    public void Spend(decimal amount) => Balance -= amount;

    partial void EnsureInvariants()
    {
        if (Balance < 0) throw new DomainException($"The wallet is overdrawn by {-Balance}.", "wallet_overdrawn");
    }
}

[Aggregate, Auditable]
public sealed partial class StandaloneAggregate
{
    public static StandaloneAggregate Create() => new();
}
