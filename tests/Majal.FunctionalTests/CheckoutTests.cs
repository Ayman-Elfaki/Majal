using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EShop.Sales.Checkouts;
using EShop.Sales.Orders;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Majal.FunctionalTests;

/// <summary>A gateway that knows whose money it holds, and that can be made to wait.</summary>
public sealed class TestGateway : IPaymentGateway
{
    private readonly ConcurrentDictionary<PaymentId, decimal> _held = [];

    public bool Declines { get; set; }

    /// <summary>Set, a capture waits for it after it was asked for.</summary>
    public TaskCompletionSource? Pause { get; set; }

    public int Captures { get; private set; }

    public int Releases { get; private set; }

    public decimal Held => _held.Values.Sum();

    public async Task<bool> CaptureAsync(PaymentId payment, Money amount, CancellationToken cancellationToken)
    {
        Captures++;
        if (Pause is { } pause) await pause.Task;
        if (Declines) return false;
        _held[payment] = amount.Value;
        return true;
    }

    public Task ReleaseAsync(PaymentId payment, CancellationToken cancellationToken)
    {
        _held.TryRemove(payment, out _);
        Releases++;
        return Task.CompletedTask;
    }
}

/// <summary>A shop with a gateway of its own, and a clock that can be turned.</summary>
public sealed class CheckoutShop(ShopApp shop, TimeProvider? clock = null) : IAsyncDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly WebApplicationFactory<Program> _app = shop.WithWebHostBuilder(web => web.ConfigureTestServices(services =>
    {
        services.AddSingleton<TestGateway>().AddSingleton<IPaymentGateway>(s => s.GetRequiredService<TestGateway>());
        if (clock is not null) services.AddSingleton(clock);
    }));

    public TestGateway Gateway => Services.GetRequiredService<TestGateway>();

    public IServiceProvider Services => _app.Services;

    public async Task<HttpStatusCode> PostAsync(string url, object body)
    {
        using var client = _app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Demo-Role", "cashier");
        return (await client.PostAsJsonAsync(url, body, Ct)).StatusCode;
    }

    public async Task<Guid> PlaceAsync()
    {
        using var client = _app.CreateClient();
        var answer = await client.PostAsJsonAsync("/api/orders", new { address = new { street = "1 Main St", city = "Khartoum" }, lines = new[] { new { sku = "ABC-1", quantity = 2, price = 10m } } }, Ct);
        answer.EnsureSuccessStatusCode();
        return (await answer.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    public Task<HttpStatusCode> PayOnlineAsync(Guid order) => PostAsync($"/api/orders/{order}/checkout", new { payment = Guid.CreateVersion7() });

    /// <summary>The states of the order and of its checkout.</summary>
    public async Task<string> StatesAsync(Guid order)
    {
        using var client = _app.CreateClient();
        var states = await Task.WhenAll(new[] { $"/api/orders/{order}", $"/api/orders/{order}/checkout" }.Select(async url => (await client.GetFromJsonAsync<JsonElement>(url, Ct)).GetProperty("state").GetString()));
        return string.Join(' ', states);
    }

    public async Task UntilAsync(Func<Task<bool>> isDone, Func<Task<string>> found)
    {
        for (var attempt = 0; !await isDone(); attempt++)
        {
            if (attempt == 400) Assert.Fail(await found());
            await Task.Delay(50, Ct);
        }
    }

    public Task UntilAsync(Guid order, string states) => UntilAsync(async () => await StatesAsync(order) == states, async () => $"Expected {states}, found {await StatesAsync(order)}.");

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}

/// <summary>An order and its money: whatever happens, the shop keeps money only for an order that it paid for.</summary>
public abstract class CheckoutTests(ShopApp shop)
{
    [Fact]
    public async Task Paid_online()
    {
        await using var app = new CheckoutShop(shop);
        var order = await app.PlaceAsync();
        Assert.Equal("open awaiting_payment", await app.StatesAsync(order));

        Assert.Equal(HttpStatusCode.NoContent, await app.PayOnlineAsync(order));

        await app.UntilAsync(order, "paid paid");
        Assert.Equal((20m, 0), (app.Gateway.Held, app.Gateway.Releases));
    }

    [Fact]
    public async Task Declined_and_tried_again()
    {
        await using var app = new CheckoutShop(shop);
        app.Gateway.Declines = true;
        var order = await app.PlaceAsync();
        await app.PayOnlineAsync(order);
        await app.UntilAsync(async () => app.Gateway.Captures == 1 && await app.StatesAsync(order) == "open awaiting_payment", () => app.StatesAsync(order));

        app.Gateway.Declines = false;
        await app.PayOnlineAsync(order);

        await app.UntilAsync(order, "paid paid");
    }

    [Theory]
    [InlineData("cancel", "cancelled")]
    [InlineData("pay", "paid")]
    public async Task Settled_before_anyone_paid_online(string how, string state)
    {
        await using var app = new CheckoutShop(shop);
        var order = await app.PlaceAsync();

        await app.PostAsync($"/api/orders/{order}/{how}", new { payment = Guid.CreateVersion7(), amount = 20m });

        // In the same commit, so there is nothing to wait for, and no way to pay any more.
        Assert.Equal($"{state} closed", await app.StatesAsync(order));
        Assert.Equal(HttpStatusCode.Conflict, await app.PayOnlineAsync(order));
        Assert.Equal(0, app.Gateway.Captures);
    }

    [Theory]
    [InlineData("cancel", "cancelled")]
    [InlineData("pay", "paid")]
    public async Task Settled_while_the_gateway_takes_the_money(string how, string state)
    {
        await using var app = new CheckoutShop(shop);
        app.Gateway.Pause = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var order = await app.PlaceAsync();
        await app.PayOnlineAsync(order);
        await app.UntilAsync(() => Task.FromResult(app.Gateway.Captures == 1), () => app.StatesAsync(order));

        await app.PostAsync($"/api/orders/{order}/{how}", new { payment = Guid.CreateVersion7(), amount = 20m });
        // It gives back what is not there yet, and believes to be done.
        await app.UntilAsync(order, $"{state} released");
        app.Gateway.Pause.SetResult();

        await app.UntilAsync(() => Task.FromResult(app.Gateway.Releases == 2), () => app.StatesAsync(order));
        await app.UntilAsync(order, $"{state} released");
        Assert.Equal(0m, app.Gateway.Held);
    }
}

/// <summary>The checkout on a clock that the tests turn.</summary>
public sealed class CheckoutTimeTests(SqliteShop shop) : IClassFixture<SqliteShop>, IAsyncLifetime
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2027, 1, 4, 9, 0, 0, TimeSpan.Zero));
    private CheckoutShop _app = null!;
    private Guid _order;

    public async ValueTask InitializeAsync()
    {
        _app = new CheckoutShop(shop, _clock);
        _order = await _app.PlaceAsync();
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private async Task<string> AfterAsync(double minutes)
    {
        _clock.Advance(TimeSpan.FromMinutes(minutes));
        await _app.Services.RunDueWorkAsync();
        return await _app.StatesAsync(_order);
    }

    [Fact]
    public async Task Nobody_pays()
    {
        Assert.Equal("open awaiting_payment", await AfterAsync(29.9));
        Assert.Equal("cancelled expired", await AfterAsync(0.2));
    }

    [Fact]
    public async Task A_declined_card_buys_no_time()
    {
        _app.Gateway.Declines = true;
        await AfterAsync(20);
        await _app.PayOnlineAsync(_order);
        Assert.Equal("open awaiting_payment", await AfterAsync(9.9));
        Assert.Equal(1, _app.Gateway.Captures);

        Assert.Equal("cancelled expired", await AfterAsync(0.2));
    }

    [Fact]
    public async Task What_is_paid_is_not_cancelled()
    {
        await _app.PayOnlineAsync(_order);

        Assert.Equal("paid paid", await AfterAsync(0));
        Assert.Equal("paid paid", await AfterAsync(10_000));
        Assert.Equal(20m, _app.Gateway.Held);
    }

    [Fact]
    public async Task The_gateway_never_answers()
    {
        _app.Gateway.Pause = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await _app.PayOnlineAsync(_order);
        await _app.UntilAsync(() => Task.FromResult(_app.Gateway.Captures == 1), () => _app.StatesAsync(_order));

        _clock.Advance(TimeSpan.FromMinutes(10.1));
        await _app.UntilAsync(_order, "cancelled released");
        _app.Gateway.Pause.SetResult();

        await _app.UntilAsync(() => Task.FromResult(_app.Gateway.Releases == 2), () => _app.StatesAsync(_order));
        await _app.UntilAsync(_order, "cancelled released");
        Assert.Equal(0m, _app.Gateway.Held);
    }
}

public sealed class SqliteCheckoutTests(SqliteShop shop) : CheckoutTests(shop), IClassFixture<SqliteShop>;

public sealed class PostgresCheckoutTests(PostgresShop shop) : CheckoutTests(shop), IClassFixture<PostgresShop>;
