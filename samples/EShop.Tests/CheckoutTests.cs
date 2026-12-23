using EShop.Billing.Checkouts;
using EShop.Billing.Receipts;
using EShop.Catalog;
using EShop.Sales;
using EShop.Sales.Orders;
using EShop.Shared;

namespace EShop.Tests;

/// <summary>An order from the shelf to the receipt, with a clock that does what we want.</summary>
public sealed class CheckoutTests
{
    [Fact]
    public async Task Nobody_pays()
    {
        await using var app = await Shop.StartAsync();
        await app.GivenTeaAsync();
        var order = await app.PlaceAsync();

        await app.AdvanceAsync(TimeSpan.FromMinutes(29));
        await app.ThenAsync<Checkout.AwaitingPayment>(order);

        await app.AdvanceAsync(TimeSpan.FromMinutes(1));
        await app.ThenAsync<Checkout.Expired>(order);
        Assert.Equal("It was not paid in time.", (await app.ThenAsync<Order.Cancelled>(order)).Reason);
        Assert.Equal([10], await app.RowsAsync((IQueryable<ProductRow> products) => products.SelectMany(p => p.Variants).Select(v => v.InStock)));
    }

    /// <summary>A module can be tested alone: Billing, which would follow the order, is stored but does not run.</summary>
    [Fact]
    public async Task Sales_does_not_need_billing()
    {
        await using var app = await TestApp<ShopDb>.StartAsync(majal => majal.Module<SalesModule>());
        await app.GivenTeaAsync();
        var order = await app.PlaceAsync();

        await app.AdvanceAsync(TimeSpan.FromDays(1));

        await app.ThenAsync<Order.Open>(order);
        Assert.Empty(await app.RowsAsync<CheckoutRow>());
    }

    /// <summary>Work in the background may run more than once.</summary>
    [Fact]
    public async Task An_order_has_one_receipt()
    {
        await using var app = await Shop.StartAsync();
        await app.GivenTeaAsync();
        var order = await app.PlaceAsync();
        await app.WhenAsync(new StartPayment.Request(order, PaymentId.New()), Shop.AsCustomer);
        await app.RunDueWorkAsync();

        await app.WhenAsync(new OrderPaid(order, Shop.Customer, Money.Create(10m)));
        await app.RunDueWorkAsync();

        Assert.Equal([order], await app.RowsAsync((IQueryable<ReceiptRow> receipts) => receipts.Select(r => r.Order)));
    }

    /// <summary>An index that the application makes itself is understood as well, also one of an entity.</summary>
    [Fact]
    public async Task Two_products_cannot_have_one_sku()
    {
        await using var app = await Shop.StartAsync();
        await app.GivenTeaAsync();

        Assert.Contains("variant_exists", (await Assert.ThrowsAnyAsync<Exception>(() => app.GivenTeaAsync())).Message);
    }

    /// <summary>The stock goes back where it came from, and that is still there.</summary>
    [Fact]
    public async Task Nobody_pays_for_what_is_not_sold_any_more()
    {
        await using var app = await Shop.StartAsync();
        var tea = await app.GivenTeaAsync();
        var order = await app.PlaceAsync();
        (await app.WhenAsync(new DiscontinueProduct.Request(tea.Id), TestUser.InRole("manager"))).Succeeded();

        await app.AdvanceAsync(TimeSpan.FromMinutes(30));

        await app.ThenAsync<Order.Cancelled>(order);
        Assert.Equal(10, (await app.ThenAsync<Product.Discontinued>(tea.Id)).Variants[0].InStock);
    }

    [Fact]
    public async Task Paid_online()
    {
        await using var app = await Shop.StartAsync();
        await app.GivenTeaAsync();
        var (order, payment) = (await app.PlaceAsync(), PaymentId.New());

        (await app.WhenAsync(new StartPayment.Request(order, payment), Shop.AsCustomer)).Raised(new CaptureDue(order, payment, Money.Create(10m)));
        await app.ThenAsync<Order.Open>(order);
        await app.RunDueWorkAsync();

        await app.ThenAsync<Order.Paid>(order);
        Assert.Equal([10m], await app.RowsAsync((IQueryable<ReceiptRow> receipts) => receipts.Select(r => r.Amount.Value)));
    }

    /// <summary>One step follows both events, whichever comes.</summary>
    [Fact]
    public async Task Paid_at_the_desk_or_cancelled()
    {
        await using var app = await Shop.StartAsync();
        await app.GivenTeaAsync();
        var (paid, cancelled) = (await app.PlaceAsync(), await app.PlaceAsync());

        (await app.WhenAsync(new PayOrder.Request(paid, PaymentId.New(), Money.Create(10m)), Shop.AsCashier)).Succeeded();
        (await app.WhenAsync(new CancelOrder.Request(cancelled, "Coffee instead."), Shop.AsCustomer)).Succeeded();

        await app.ThenAsync<Checkout.Closed>(paid);
        await app.ThenAsync<Checkout.Closed>(cancelled);
    }

    /// <summary>A gateway that is down costs an attempt, not the payment.</summary>
    [Fact]
    public async Task The_gateway_is_down_for_a_moment()
    {
        var gateway = new ShakyGateway { IsDown = true };
        await using var app = await Shop.StartAsync(gateway);
        await app.GivenTeaAsync();
        var order = await app.PlaceAsync();
        await app.WhenAsync(new StartPayment.Request(order, PaymentId.New()), Shop.AsCustomer);

        var failure = await Assert.ThrowsAsync<ExpectationException>(app.RunDueWorkAsync);
        Assert.Equal("billing.CapturePayment failed in the background: The gateway is down.", failure.Message);

        gateway.IsDown = false;
        await app.AdvanceAsync(TimeSpan.FromSeconds(1));
        await app.ThenAsync<Order.Paid>(order);
    }

    [Fact]
    public async Task Somebody_else_does_not_even_learn_that_there_is_an_order()
    {
        await using var app = await Shop.StartAsync();
        await app.GivenTeaAsync();
        var order = await app.PlaceAsync();

        (await app.WhenAsync(new CancelOrder.Request(order, null), TestUser.Of(Guid.NewGuid().ToString(), "customer"))).Refused("order_not_found");
        (await app.WhenAsync(new CancelOrder.Request(order, null))).NeedsSignIn();
    }

    [Fact]
    public async Task What_is_sold_out_is_not_ordered()
    {
        await using var app = await Shop.StartAsync();
        await app.GivenTeaAsync();

        (await app.WhenAsync(new PlaceOrder.Request(Shop.Address, NonEmptyList.Of(new PlaceOrder.Item(Shop.Tea, Quantity.Create(11)))), Shop.AsCustomer)).Refused("out_of_stock");

        Assert.Empty(await app.RowsAsync<OrderRow>());
    }

    private sealed class ShakyGateway : IPaymentGateway
    {
        public bool IsDown { get; set; }

        public Task<bool> CaptureAsync(PaymentId payment, Money amount, CancellationToken cancellationToken) =>
            IsDown ? throw new HttpRequestException("The gateway is down.") : Task.FromResult(true);

        public Task ReleaseAsync(PaymentId payment, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
