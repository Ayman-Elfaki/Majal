using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EShop.Sales.Orders;
using EShop.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace Majal.FunctionalTests;

/// <summary>Products, and what the three modules of the shop do to each other, over HTTP.</summary>
public abstract class CatalogApiTests(ShopApp shop)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _prefix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(HttpMethod method, string url, object? body = null, string? role = "manager", Guid? user = null)
    {
        using var client = shop.ClientOf(role, user);
        using var request = new HttpRequestMessage(method, "/api" + url) { Content = body is null ? null : JsonContent.Create(body) };
        var response = await client.SendAsync(request, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        return (response.StatusCode, text.Length == 0 ? default : JsonElement.Parse(text));
    }

    private async Task<Guid> AddProductAsync(string name, string sku, int stock, decimal price = 3m)
    {
        var id = (await SendAsync(HttpMethod.Post, "/products", new { name })).Body.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Post, $"/products/{id}/variants", new { sku, name = "One", price })).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Post, $"/products/{id}/stock", new { sku, quantity = stock })).Status);
        return id;
    }

    private Task<(HttpStatusCode Status, JsonElement Body)> OrderAsync(string sku, int quantity, Guid? customer = null) =>
        SendAsync(HttpMethod.Post, "/orders", new { address = new { street = "1 Main St", city = "Khartoum" }, lines = new[] { new { sku, quantity } } }, "customer", customer);

    private async Task<string[]> NamesAsync(string url, string role = "manager") =>
        [.. (await SendAsync(HttpMethod.Get, url, role: role)).Body.GetProperty("items").EnumerateArray().Select(p => p.GetProperty("name").GetString()!)];

    private async Task<string> MovementsAsync(Guid product) => string.Join(' ', (await SendAsync(HttpMethod.Get, $"/products/{product}/movements")).Body.GetProperty("items").EnumerateArray()
        .Select(m => $"{m.GetProperty("kind").GetString()}:{m.GetProperty("change").GetInt32()}={m.GetProperty("inStock").GetInt32()}"));

    private static void AssertProblem(HttpStatusCode status, string code, (HttpStatusCode Status, JsonElement Body) answer) =>
        Assert.Equal((status, code), (answer.Status, answer.Body.GetProperty("code").GetString()));

    [Fact]
    public async Task Products_are_listed_by_name_and_found_by_name_or_sku()
    {
        await AddProductAsync($"{_prefix} Tea", $"{_prefix}-T", 1);
        await AddProductAsync($"{_prefix} Coffee", $"{_prefix}-C", 1);

        Assert.Equal([$"{_prefix} Coffee", $"{_prefix} Tea"], await NamesAsync($"/products?search={_prefix.ToLowerInvariant()}"));
        Assert.Equal([$"{_prefix} Tea"], await NamesAsync($"/products?search={_prefix}-t"));

        var first = (await SendAsync(HttpMethod.Get, $"/products?search={_prefix}&size=1", role: null)).Body;
        Assert.Equal([$"{_prefix} Tea"], await NamesAsync($"/products?search={_prefix}&size=1&after={first.GetProperty("end").GetString()}"));
        var variant = first.GetProperty("items")[0].GetProperty("variants")[0];
        Assert.Equal(($"{_prefix}-C", 3m, 1), (variant.GetProperty("sku").GetString(), variant.GetProperty("price").GetDecimal(), variant.GetProperty("inStock").GetInt32()));
    }

    [Fact]
    public async Task A_discontinued_product_is_gone_until_it_is_relisted()
    {
        var name = $"{_prefix} Mug";
        var id = await AddProductAsync(name, _prefix, 1);

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, $"/products/{id}", user: ShopClients.Customer)).Status);
        Assert.Empty(await NamesAsync($"/products?search={_prefix}"));
        var gone = Assert.Single((await SendAsync(HttpMethod.Get, "/products/discontinued")).Body.GetProperty("items").EnumerateArray(), p => p.GetProperty("name").GetString() == name);
        Assert.Equal(ShopClients.Customer.ToString(), gone.GetProperty("by").GetString());
        AssertProblem(HttpStatusCode.NotFound, "product_not_found", await SendAsync(HttpMethod.Delete, $"/products/{id}"));
        AssertProblem(HttpStatusCode.UnprocessableEntity, "sku_unknown", await OrderAsync(_prefix, 1));

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Post, $"/products/{id}/relist")).Status);
        Assert.Equal([name], await NamesAsync($"/products?search={_prefix}"));
    }

    [Fact]
    public async Task Only_a_manager_changes_products()
    {
        AssertProblem(HttpStatusCode.Forbidden, "forbidden", await SendAsync(HttpMethod.Post, "/products", new { name = "Tea" }, "cashier"));
        AssertProblem(HttpStatusCode.Unauthorized, "unauthenticated", await SendAsync(HttpMethod.Get, "/products/discontinued", role: null));
    }

    [Fact]
    public async Task A_sku_is_there_once()
    {
        var first = await AddProductAsync("Tea", _prefix, 1);
        var second = (await SendAsync(HttpMethod.Post, "/products", new { name = "Coffee" })).Body.GetProperty("id").GetGuid();
        var variant = new { sku = _prefix, name = "One", price = 1 };

        AssertProblem(HttpStatusCode.UnprocessableEntity, "sku_taken", await SendAsync(HttpMethod.Post, $"/products/{first}/variants", variant));
        AssertProblem(HttpStatusCode.Conflict, "sku_taken", await SendAsync(HttpMethod.Post, $"/products/{second}/variants", variant));
        var wrong = await SendAsync(HttpMethod.Post, $"/products/{second}/variants", new { sku = "OK-1", name = "One", price = -1 });
        Assert.Equal("money_negative", wrong.Body.GetProperty("errors")[0].GetProperty("code").GetString());
    }

    [Fact]
    public async Task Stock_goes_with_an_order_and_comes_back_when_it_is_cancelled()
    {
        var product = await AddProductAsync("Tea", _prefix, 5);

        var order = (await OrderAsync(_prefix, 2)).Body.GetProperty("id").GetGuid();
        Assert.Equal("Sold:-2=3 Received:5=5", await MovementsAsync(product));

        // Too many: no order, and nothing taken.
        AssertProblem(HttpStatusCode.UnprocessableEntity, "out_of_stock", await OrderAsync(_prefix, 4));
        Assert.Equal("Sold:-2=3 Received:5=5", await MovementsAsync(product));

        await SendAsync(HttpMethod.Post, $"/orders/{order}/cancel", new { }, "customer");
        Assert.Equal("Returned:2=5 Sold:-2=3 Received:5=5", await MovementsAsync(product));
    }

    [Fact]
    public async Task Stock_comes_back_to_a_product_that_is_not_sold_any_more()
    {
        var product = await AddProductAsync("Tea", _prefix, 5);
        var order = (await OrderAsync(_prefix, 2)).Body.GetProperty("id").GetGuid();
        await SendAsync(HttpMethod.Delete, $"/products/{product}");

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Post, $"/orders/{order}/cancel", new { }, "customer")).Status);

        Assert.Equal("Returned:2=5 Sold:-2=3 Received:5=5", await MovementsAsync(product));
        Assert.Empty(await NamesAsync($"/products?search={_prefix}"));
    }

    [Fact]
    public async Task Customers_see_only_what_is_theirs()
    {
        var (own, other) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await AddProductAsync("Tea", _prefix, 5);
        var order = (await OrderAsync(_prefix, 1, own)).Body.GetProperty("id").GetGuid();
        var payment = new { payment = Guid.CreateVersion7(), amount = 3m };

        foreach (var url in new[] { $"/orders/{order}", $"/orders/{order}/checkout" })
        {
            Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, url, null, "customer", own)).Status);
            Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, url, null, "customer", other)).Status);
        }

        AssertProblem(HttpStatusCode.NotFound, "order_not_found", await SendAsync(HttpMethod.Post, $"/orders/{order}/cancel", new { }, "customer", other));
        AssertProblem(HttpStatusCode.NotFound, "checkout_not_found", await SendAsync(HttpMethod.Post, $"/orders/{order}/checkout", new { payment.payment }, "customer", other));
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Post, $"/orders/{order}/pay", payment, "cashier")).Status);

        // The receipt follows in the background, and belongs to the customer although nobody asked for it.
        for (var attempt = 0; await CountAsync("/receipts", own) == 0 && attempt < 200; attempt++) await Task.Delay(50, Ct);
        Assert.Equal((1, 0), (await CountAsync("/receipts", own), await CountAsync("/receipts", other)));
        Assert.Equal((1, 0), (await CountAsync("/orders?state=paid", own), await CountAsync("/orders?state=open", own)));
        Assert.Equal(0, await CountAsync("/orders", other));

        async Task<int> CountAsync(string url, Guid customer) => (await SendAsync(HttpMethod.Get, url, null, "customer", customer)).Body.GetProperty("items").GetArrayLength();
    }

    [Fact]
    public async Task Billing_hears_when_an_order_is_not_open_any_more()
    {
        await AddProductAsync("Tea", _prefix, 5);
        var id = OrderId.Create((await OrderAsync(_prefix, 1)).Body.GetProperty("id").GetGuid());
        await SendAsync(HttpMethod.Post, $"/orders/{id.Value}/cancel", new { }, "customer");

        await using var scope = shop.Services.CreateAsyncScope();
        scope.ServiceProvider.ActAsSystem();
        var desk = scope.ServiceProvider.GetRequiredService<OrderDesk>();
        Assert.Equal("order_not_open", (await desk.PayAsync(id, PaymentId.New(), Money.Create(3m), Ct))?.Code);
        Assert.Equal("order_not_found", (await desk.CancelAsync(OrderId.New(), "", Ct))?.Code);
    }

    [Theory]
    [InlineData("catalog", "ProductRow")]
    [InlineData("sales", "OrderRow")]
    [InlineData("billing", "CheckoutRow")]
    public async Task Every_module_has_tables_of_its_own(string module, string row)
    {
        await using var scope = shop.Services.CreateAsyncScope();
        var table = scope.ServiceProvider.GetRequiredService<EShop.ShopDb>().Model.GetEntityTypes().Single(t => t.ClrType.Name == row);
        Assert.StartsWith(module, (string?)table["Relational:Schema"] ?? (string?)table["Relational:TableName"]);
    }
}

public sealed class SqliteCatalogApiTests(SqliteShop shop) : CatalogApiTests(shop), IClassFixture<SqliteShop>;

public sealed class PostgresCatalogApiTests(PostgresShop shop) : CatalogApiTests(shop), IClassFixture<PostgresShop>;
