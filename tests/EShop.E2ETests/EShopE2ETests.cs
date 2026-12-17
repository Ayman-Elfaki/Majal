using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using EShop.Modules.Categories.Entities;
using EShop.Modules.Categories.ValueObjects;
using EShop.Modules.Products.Entities;
using EShop.Modules.Products.ValueObjects;
using EShop.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace EShop.E2ETests;

public class EShopApplicationFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _dbPath;

    public EShopApplicationFactory()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"EShop_Test_{Guid.NewGuid():N}.db");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:DefaultConnection", $"Data Source={_dbPath}");
    }

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public new async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();

        if (File.Exists(_dbPath))
        {
            try { File.Delete(_dbPath); } catch { }
        }
    }
}

public class EShopE2ETests : IClassFixture<EShopApplicationFactory>
{
    private readonly HttpClient _client;
    private readonly EShopApplicationFactory _factory;

    public EShopE2ETests(EShopApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Categories_CreateAndList_Success()
    {
        var ct = TestContext.Current.CancellationToken;
        var categoryPayload = new
        {
            Name = "Books",
            Translations = new[]
            {
                new { Description = "Printed and digital books", Locale = "en-US" }
            }
        };

        var postResponse = await _client.PostAsJsonAsync("/categories", categoryPayload, ct);
        Assert.Equal(HttpStatusCode.Created, postResponse.StatusCode);

        var getResponse = await _client.GetAsync("/categories", ct);
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);

        var content = await getResponse.Content.ReadAsStringAsync(ct);
        Assert.Contains("Books", content);
    }

    [Fact]
    public async Task Categories_Browse_PagesByNameWithKeysets()
    {
        var ct = TestContext.Current.CancellationToken;
        foreach (var name in new[] { "Zz Garden", "Zz Audio", "Zz Toys" })
        {
            var created = await _client.PostAsJsonAsync("/categories", new { Name = name, Translations = new[] { new { Description = name, Locale = "en-US" } } }, ct);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        var names = new List<string>();
        string? after = null;
        while (true)
        {
            var url = "/categories/browse?size=2" + (after is null ? "" : $"&after={after}");
            var page = JsonNode.Parse(await _client.GetStringAsync(url, ct))!;
            var items = page["items"]!.AsArray();
            names.AddRange(items.Select(i => i!["name"]!.GetValue<string>()));
            if (!page["hasNext"]!.GetValue<bool>()) break;
            after = Uri.EscapeDataString(page["endCursor"]!.GetValue<string>());
        }

        var all = JsonNode.Parse(await _client.GetStringAsync("/categories", ct))!.AsArray();
        Assert.Equal(all.Count, names.Count);
        Assert.Equal(names.Distinct(), names);
        Assert.Equal(names.Order(StringComparer.Ordinal), names);
        Assert.Equal(["Zz Audio", "Zz Garden", "Zz Toys"], names.Where(n => n.StartsWith("Zz ")));
    }

    [Fact]
    public async Task Products_CreateAndGet_UsesFromPolymorphicMapping()
    {
        var ct = TestContext.Current.CancellationToken;

        // 1. Create category
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EShopDbContext>();

        var category = Category.Create(
            CategoryName.Create("Gadgets"),
            [CategoryTranslation.Create("Modern gadgets", "en-US")]);
        db.Categories.Add(category);
        await db.SaveChangesAsync(ct);

        // 2. Create physical product
        var physicalPayload = new
        {
            CategoryId = category.Id,
            Sku = "GAD-001",
            PriceAmount = 99.99m,
            PriceCurrency = "USD",
            WeightKg = 1.5m,
            InitialStockQuantity = 10u,
            Tags = new[] { "tech", "gadget" },
            Translations = new[]
            {
                new { Name = "Smart Thermostat", Description = "Connected thermostat", Locale = "en-US" }
            }
        };

        var physicalResponse = await _client.PostAsJsonAsync("/products/physical", physicalPayload, ct);
        Assert.Equal(HttpStatusCode.OK, physicalResponse.StatusCode);

        // 3. Create digital product
        var digitalPayload = new
        {
            CategoryId = category.Id,
            Sku = "DIG-001",
            Price = new { Amount = 19.99m, Currency = "USD" },
            DownloadUrl = "https://downloads.example.com/gadget-manual.pdf",
            InitialStockQuantity = 100u,
            Tags = new[] { "digital", "manual" },
            Translations = new[]
            {
                new { Name = "Thermostat Manual", Description = "PDF User Guide", Locale = "en-US" }
            }
        };

        var digitalResponse = await _client.PostAsJsonAsync("/products/digital", digitalPayload, ct);
        Assert.Equal(HttpStatusCode.OK, digitalResponse.StatusCode);

        // 4. Query /products which uses ProductDto.FromEntity(p)
        var getProductsResponse = await _client.GetAsync("/products", ct);
        Assert.Equal(HttpStatusCode.OK, getProductsResponse.StatusCode);

        var json = await getProductsResponse.Content.ReadFromJsonAsync<JsonArray>(cancellationToken: ct);
        Assert.NotNull(json);
        Assert.NotEmpty(json);

        // Check polymorphic properties are mapped via From
        var hasPhysical = json.Any(item =>
            item?["product"]?["weightKg"]?.GetValue<decimal>() == 1.5m &&
            item?["product"]?["sku"]?.GetValue<string>() == "GAD-001");
        Assert.True(hasPhysical);

        var hasDigital = json.Any(item =>
            item?["product"]?["downloadUrl"]?.GetValue<string>() == "https://downloads.example.com/gadget-manual.pdf" &&
            item?["product"]?["sku"]?.GetValue<string>() == "DIG-001");
        Assert.True(hasDigital);
    }

    [Fact]
    public async Task Products_ListDeleted_UsesGeneratedProjections()
    {
        var ct = TestContext.Current.CancellationToken;

        // 1. Create category and an deleted product directly
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EShopDbContext>();

        var category = Category.Create(
            CategoryName.Create("Deleted Category"),
            [CategoryTranslation.Create("Category for deleted", "en-US")]);
        db.Categories.Add(category);
        await db.SaveChangesAsync(ct);

        var physicalProduct = PhysicalProduct.Create(
            ProductSku.Create("ARCH-PHYS-01"),
            Money.Create(49.99m, "USD"),
            category,
            ProductTags.Create(["clearance"]),
            [ProductTranslation.Create("Old Item", "Discontinued physical item", "en-US")],
            2.0m,
            5u);
        physicalProduct.Delete(DateTimeOffset.UtcNow);

        var digitalProduct = DigitalProduct.Create(
            ProductSku.Create("ARCH-DIG-01"),
            Money.Create(9.99m, "USD"),
            category,
            ProductTags.Create(["clearance", "v1"]),
            [ProductTranslation.Create("Old Ebook", "Discontinued ebook", "en-US")],
            "https://downloads.example.com/old.pdf",
            0u);
        digitalProduct.Delete(DateTimeOffset.UtcNow);

        db.Products.AddRange(physicalProduct, digitalProduct);
        await db.SaveChangesAsync(ct);

        // 2. Query /admin/products/deleted which uses ProductDto.DeletedPhysicalProductDto.Projection
        // and ProductDto.DeletedDigitalProductDto.Projection
        var response = await _client.GetAsync("/admin/products/deleted", ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json = await response.Content.ReadFromJsonAsync<JsonArray>(cancellationToken: ct);
        Assert.NotNull(json);

        var deletedPhys = json.FirstOrDefault(item => item?["sku"]?.GetValue<string>() == "ARCH-PHYS-01");
        Assert.NotNull(deletedPhys);
        Assert.True(deletedPhys["id"]?.GetValue<Guid>() is { } physId && physId != Guid.Empty);
        Assert.Equal(49.99m, deletedPhys["priceAmount"]?.GetValue<decimal>());
        Assert.Equal("USD", deletedPhys["priceCurrency"]?.GetValue<string>());
        Assert.Equal(2.0m, deletedPhys["weightKg"]?.GetValue<decimal>());
        Assert.Equal(5u, deletedPhys["initialStockQuantity"]?.GetValue<uint>());

        var deletedDig = json.FirstOrDefault(item => item?["sku"]?.GetValue<string>() == "ARCH-DIG-01");
        Assert.NotNull(deletedDig);
        Assert.True(deletedDig["id"]?.GetValue<Guid>() is { } digId && digId != Guid.Empty);
        Assert.Equal(9.99m, deletedDig["priceAmount"]?.GetValue<decimal>());
        Assert.Equal("https://downloads.example.com/old.pdf", deletedDig["downloadUrl"]?.GetValue<string>());
    }

    [Fact]
    public async Task Products_DiscontinueUnknown_IsANotFoundProblem()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await _client.DeleteAsync($"/products/{Guid.CreateVersion7()}", ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken: ct);
        Assert.Equal("not_found", problem?["code"]?.GetValue<string>());
    }

    [Fact]
    public async Task Customers_RegisterAndList_UsesFrom()
    {
        var ct = TestContext.Current.CancellationToken;
        var registerPayload = new
        {
            Name = "Grace Hopper",
            Email = "grace.hopper@example.com"
        };

        var postResponse = await _client.PostAsJsonAsync("/customers", registerPayload, ct);
        Assert.Equal(HttpStatusCode.OK, postResponse.StatusCode);

        var getResponse = await _client.GetAsync("/customers", ct);
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);

        var json = await getResponse.Content.ReadFromJsonAsync<JsonArray>(cancellationToken: ct);
        Assert.NotNull(json);

        var customer = json.FirstOrDefault(c =>
            c?["customer"]?["name"]?.GetValue<string>() == "Grace Hopper" &&
            c?["customer"]?["email"]?.GetValue<string>() == "grace.hopper@example.com");

        Assert.NotNull(customer);
    }

    [Fact]
    public async Task Orders_PlaceAndList_UsesFromWithPolymorphicPayment()
    {
        var ct = TestContext.Current.CancellationToken;
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EShopDbContext>();

        // Seed Category, Product, Customer
        var category = Category.Create(
            CategoryName.Create("Order Category"),
            [CategoryTranslation.Create("For ordering", "en-US")]);
        db.Categories.Add(category);
        await db.SaveChangesAsync(ct);

        var product = PhysicalProduct.Create(
            ProductSku.Create("ORD-PROD-01"),
            Money.Create(25.00m, "USD"),
            category,
            ProductTags.Create(["shop"]),
            [ProductTranslation.Create("Orderable Item", "Great item", "en-US")],
            1.0m,
            50u);
        db.Products.Add(product);

        var customer = EShop.Modules.Customers.Entities.Customer.Create(
            EShop.Modules.Customers.ValueObjects.CustomerName.Create("Alice Smith"),
            EShop.Modules.Customers.ValueObjects.CustomerEmail.Create("alice@example.com"));
        db.Customers.Add(customer);
        await db.SaveChangesAsync(ct);

        // Place order with CreditCardPayment
        var orderPayload = new JsonObject
        {
            ["customerId"] = customer.Id,
            ["lines"] = new JsonArray
            {
                new JsonObject
                {
                    ["productId"] = product.Id,
                    ["quantity"] = 2,
                    ["amountUnitPrice"] = 25.00m,
                    ["currencyUnitPrice"] = "USD"
                }
            },
            ["paymentMethod"] = new JsonObject
            {
                ["$type"] = "creditCardPayment",
                ["cardholderName"] = "Alice Smith",
                ["last4Digits"] = "1234"
            }
        };

        var postResponse = await _client.PostAsJsonAsync("/orders", orderPayload, ct);
        Assert.Equal(HttpStatusCode.OK, postResponse.StatusCode);

        var postResult = await postResponse.Content.ReadFromJsonAsync<JsonObject>(cancellationToken: ct);
        Assert.NotNull(postResult);
        var orderId = postResult["id"]?.GetValue<Guid>();
        Assert.NotNull(orderId);
        Assert.NotEqual(Guid.Empty, orderId.Value);

        // List orders: uses OrderDto.FromEntity(o)
        var listResponse = await _client.GetAsync("/orders", ct);
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);

        var listJson = await listResponse.Content.ReadFromJsonAsync<JsonArray>(cancellationToken: ct);
        Assert.NotNull(listJson);

        var orderItem = listJson.FirstOrDefault(o => o?["id"]?.GetValue<Guid>() == orderId.Value);
        Assert.NotNull(orderItem);
        Assert.NotNull(orderItem["order"]);

        // Verify nested CreditCardPayment was mapped via From
        var payment = orderItem["order"]?["paymentMethod"];
        Assert.NotNull(payment);
        Assert.Equal("Alice Smith", payment["cardholderName"]?.GetValue<string>());
        Assert.Equal(orderId.Value, orderItem["order"]?["id"]?.GetValue<Guid>());

        // Get single order: uses OrderDto.FromEntity(order)
        var getSingleResponse = await _client.GetAsync($"/orders/{orderId.Value}", ct);
        Assert.Equal(HttpStatusCode.OK, getSingleResponse.StatusCode);

        var singleJson = await getSingleResponse.Content.ReadFromJsonAsync<JsonObject>(cancellationToken: ct);
        Assert.NotNull(singleJson);
        var returnedId = singleJson["id"]?.GetValue<Guid>();
        Assert.Equal(orderId.Value, returnedId);
        Assert.Equal(orderId.Value, singleJson["order"]?["id"]?.GetValue<Guid>());
        Assert.Equal(customer.Id, singleJson["order"]?["customerId"]?.GetValue<Guid>());
    }

    [Fact]
    public async Task Orders_StatusChanges_FollowTheStateMachine_AndRefuseAStaleVersion()
    {
        var ct = TestContext.Current.CancellationToken;
        Guid customerId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EShopDbContext>();
            var category = Category.Create(
                CategoryName.Create("Status Category"),
                [CategoryTranslation.Create("For status changes", "en-US")]);
            var product = PhysicalProduct.Create(
                ProductSku.Create("STATUS-01"),
                Money.Create(10.00m, "USD"),
                category,
                ProductTags.Create(["shop"]),
                [ProductTranslation.Create("Status Item", "An item", "en-US")],
                1.0m,
                5u);
            var customer = EShop.Modules.Customers.Entities.Customer.Create(
                EShop.Modules.Customers.ValueObjects.CustomerName.Create("Omar 100%_Status"),
                EShop.Modules.Customers.ValueObjects.CustomerEmail.Create("omar@example.com"));
            db.Categories.Add(category);
            db.Products.Add(product);
            db.Customers.Add(customer);
            await db.SaveChangesAsync(ct);
            customerId = customer.Id;

            var place = await _client.PostAsJsonAsync("/orders", new JsonObject
            {
                ["customerId"] = customer.Id,
                ["lines"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["productId"] = product.Id, ["quantity"] = 1, ["amountUnitPrice"] = 10.00m,
                        ["currencyUnitPrice"] = "USD"
                    }
                },
                ["paymentMethod"] = new JsonObject { ["$type"] = "payPalPayment", ["payerEmail"] = "omar@example.com" }
            }, ct);
            Assert.Equal(HttpStatusCode.OK, place.StatusCode);
            var orderId = (await place.Content.ReadFromJsonAsync<JsonObject>(ct))!["id"]!.GetValue<Guid>();

            // A new order is Placed, with one timeline step, and the reaction counted it in the same save.
            var placed = (await _client.GetFromJsonAsync<JsonObject>($"/orders/{orderId}", ct))!;
            Assert.Equal("Placed", placed["status"]!.GetValue<string>());
            Assert.Equal(["Paid", "Canceled"], placed["nextStates"]!.AsArray().Select(s => s!.GetValue<string>()));
            Assert.Equal("placed", placed["timeline"]![0]!["event"]!.GetValue<string>());
            // Logged with an Actor<Guid>, so the step keeps the customer's id beside their name.
            Assert.Equal(customerId.ToString(), placed["timeline"]![0]!["actorId"]!.GetValue<string>());
            var version = placed["version"]!.GetValue<uint>();

            var customers = (await _client.GetFromJsonAsync<JsonArray>("/customers?search=100%25_", ct))!;
            var match = Assert.Single(customers);
            Assert.Equal(customerId, match!["id"]!.GetValue<Guid>());
            Assert.Equal(1, match["ordersPlaced"]!.GetValue<int>());

            // Paying moves the order on and bumps its version.
            var pay = await _client.PostAsJsonAsync($"/orders/{orderId}/status",
                new { status = "Paid", version, note = "Card captured" }, ct);
            Assert.Equal(HttpStatusCode.OK, pay.StatusCode);
            var paid = (await pay.Content.ReadFromJsonAsync<JsonObject>(ct))!;
            Assert.Equal(version + 1, paid["version"]!.GetValue<uint>());

            // The version read before paying is stale now: 409.
            var stale = await _client.PostAsJsonAsync($"/orders/{orderId}/status",
                new { status = "Canceled", version, note = (string?)null }, ct);
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

            // Delivered can't follow Paid directly: 422 with the generated code.
            var skip = await _client.PostAsJsonAsync($"/orders/{orderId}/status",
                new { status = "Delivered", version = version + 1, note = (string?)null }, ct);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, skip.StatusCode);
            Assert.Equal("invalid_order_status_transition",
                (await skip.Content.ReadFromJsonAsync<JsonObject>(ct))!["code"]!.GetValue<string>());

            var history = (await _client.GetFromJsonAsync<JsonObject>($"/orders/{orderId}", ct))!["timeline"]!.AsArray();
            Assert.Equal(["placed", "paid"], history.Select(e => e!["event"]!.GetValue<string>()));
            Assert.Equal("Card captured", history[1]!["note"]!.GetValue<string>());
        }
    }
}
