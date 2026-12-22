using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EShop.Sales.Receipts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Majal.FunctionalTests;

/// <summary>The order slice over HTTP: endpoint, validation, policy, load, transition, save and event.</summary>
public abstract class OrderApiTests(ShopApp shop)
{
    private static readonly object Address = new { street = "1 Main St", city = "Khartoum" };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_order_is_placed_and_paid_and_a_receipt_follows()
    {
        var id = await PlaceAsync();
        var payment = Guid.CreateVersion7();

        var paid = await PostAsync($"/api/orders/{id}/pay", new { payment, amount = 25m });

        Assert.Equal(HttpStatusCode.OK, paid.Status);
        Assert.Equal("paid", paid.Body.GetProperty("state").GetString());
        Assert.Equal(2, paid.Body.GetProperty("version").GetInt64());
        var stored = await GetAsync(id);
        Assert.Equal("paid", stored.GetProperty("state").GetString());
        Assert.Equal(payment, stored.GetProperty("payment").GetProperty("id").GetGuid());
        Assert.Equal("ABC-1", stored.GetProperty("lines")[0].GetProperty("sku").GetString());

        Assert.Equal(25m, Assert.Single(await ReceiptsAsync(id)).Amount.Value);
    }

    [Fact]
    public async Task Paying_twice_is_a_conflict()
    {
        var id = await PlaceAsync();
        await PostAsync($"/api/orders/{id}/pay", new { payment = Guid.CreateVersion7(), amount = 25m });

        AssertProblem(HttpStatusCode.Conflict, "order_not_open", await PostAsync($"/api/orders/{id}/pay", new { payment = Guid.CreateVersion7(), amount = 25m }));
        AssertProblem(HttpStatusCode.Conflict, "order_not_open", await PostAsync($"/api/orders/{id}/cancel", new { }));
    }

    [Fact]
    public async Task A_cancelled_order_drops_what_only_open_orders_have()
    {
        var id = await PlaceAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync($"/api/orders/{id}/cancel", new { reason = "changed my mind" })).Status);

        var stored = await GetAsync(id);
        Assert.Equal("cancelled", stored.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, stored.GetProperty("lines").ValueKind);
    }

    [Fact]
    public async Task A_broken_rule_changes_nothing()
    {
        var id = await PlaceAsync();

        AssertProblem(HttpStatusCode.UnprocessableEntity, "wrong_amount", await PostAsync($"/api/orders/{id}/pay", new { payment = Guid.CreateVersion7(), amount = 1m }));

        Assert.Equal("open", (await GetAsync(id)).GetProperty("state").GetString());
    }

    [Fact]
    public async Task Every_wrong_field_is_reported_at_once()
    {
        var answer = await PostAsync("/api/orders", new
        {
            address = new { street = "1 Main St" },
            lines = new object[] { new { sku = "x", quantity = 1, price = 1 }, new { sku = "ABC", quantity = 0, price = "free" } },
        });

        AssertProblem(HttpStatusCode.BadRequest, "invalid", answer);
        var errors = answer.Body.GetProperty("errors").EnumerateArray()
            .Select(e => $"{e.GetProperty("field").GetString()} {e.GetProperty("code").GetString()}");
        Assert.Equal(["address.city required", "lines[0].sku sku_length", "lines[1].quantity quantity_range", "lines[1].price malformed"], errors);
    }

    [Theory]
    [InlineData("""{ "address": { "street": "a", "city": "b" }, "lines": [] }""", "lines empty")]
    [InlineData("""{ "address": { "street": "a", "city": "b" }, "lines": [{ "sku": "ABC", "quantity": 1, "price": -1 }] }""", "lines[0].price money_negative")]
    [InlineData("""{ "address": { "street": "a", "city": "b" }, "lines": [{ "sku": "ABC", "quantity": 1, "price": 1 }, { "sku": "abc", "quantity": 1, "price": 1 }] }""", "lines sku_repeated")]
    [InlineData("{ nonsense", " malformed")]
    [InlineData("[]", "address required")]
    public async Task A_bad_body_is_refused(string body, string expected)
    {
        using var client = shop.CreateClient();
        var response = await client.PostAsync("/api/orders", new StringContent(body, null, "application/json"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors")[0];
        Assert.Equal(expected, $"{error.GetProperty("field").GetString()} {error.GetProperty("code").GetString()}");
    }

    [Fact]
    public async Task Only_a_cashier_may_take_payments()
    {
        var id = await PlaceAsync();
        var body = new { payment = Guid.CreateVersion7(), amount = 25m };

        AssertProblem(HttpStatusCode.Unauthorized, "unauthenticated", await PostAsync($"/api/orders/{id}/pay", body, role: null));
        AssertProblem(HttpStatusCode.Forbidden, "forbidden", await PostAsync($"/api/orders/{id}/pay", body, role: "waiter"));
    }

    [Fact]
    public async Task A_stranger_learns_nothing_about_their_request()
    {
        using var client = shop.CreateClient();
        var response = await client.PostAsync("/api/orders/nonsense/pay", new StringContent("{ nonsense", null, "application/json"), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task An_unknown_order_is_not_found()
    {
        AssertProblem(HttpStatusCode.NotFound, "order_not_found",
            await PostAsync($"/api/orders/{Guid.CreateVersion7()}/pay", new { payment = Guid.CreateVersion7(), amount = 25m }));
        using var client = shop.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/orders/{Guid.CreateVersion7()}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/orders/nonsense", Ct)).StatusCode);
    }

    [Fact]
    public async Task A_caller_with_an_old_version_is_refused()
    {
        var id = await PlaceAsync();

        AssertProblem(HttpStatusCode.Conflict, "concurrency",
            await PostAsync($"/api/orders/{id}/pay", new { payment = Guid.CreateVersion7(), amount = 25m, version = 7 }));
    }

    [Fact]
    public async Task Of_two_payments_at_once_one_wins()
    {
        var id = await PlaceAsync();

        var answers = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => PostAsync($"/api/orders/{id}/pay", new { payment = Guid.CreateVersion7(), amount = 25m })));

        Assert.Single(answers, a => a.Status == HttpStatusCode.OK);
        Assert.Equal(7, answers.Count(a => a.Status == HttpStatusCode.Conflict));
        Assert.Single(await ReceiptsAsync(id));
    }

    /// <summary>The receipts of an order, once the first one is there: it follows in the background.</summary>
    private async Task<List<ReceiptRow>> ReceiptsAsync(Guid order)
    {
        for (var attempt = 0; ; attempt++)
        {
            await using var scope = shop.Services.CreateAsyncScope();
            var receipts = (await scope.ServiceProvider.GetRequiredService<IQueryable<ReceiptRow>>().ToListAsync(Ct)).Where(r => r.Order.Value == order).ToList();
            if (receipts.Count > 0 || attempt == 200) return receipts;
            await Task.Delay(50, Ct);
        }
    }

    private async Task<Guid> PlaceAsync()
    {
        var answer = await PostAsync("/api/orders", new
        {
            address = Address,
            lines = new[] { new { sku = " abc-1 ", quantity = 2, price = 10m }, new { sku = "ABC-2", quantity = 1, price = 5m } },
        }, role: null);
        Assert.Equal(HttpStatusCode.Created, answer.Status);
        return answer.Body.GetProperty("id").GetGuid();
    }

    private async Task<JsonElement> GetAsync(Guid id)
    {
        using var client = shop.CreateClient();
        return await client.GetFromJsonAsync<JsonElement>($"/api/orders/{id}", Ct);
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> PostAsync(string url, object body, string? role = "cashier")
    {
        using var client = shop.CreateClient();
        if (role is not null) client.DefaultRequestHeaders.Add("X-Demo-Role", role);
        var response = await client.PostAsJsonAsync(url, body, Ct);
        var json = response.Content.Headers.ContentLength is 0 || response.StatusCode == HttpStatusCode.NoContent
            ? default
            : await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        return (response.StatusCode, json);
    }

    private static void AssertProblem(HttpStatusCode status, string code, (HttpStatusCode Status, JsonElement Body) answer)
    {
        Assert.Equal((status, code), (answer.Status, answer.Body.GetProperty("code").GetString()));
    }
}
