using System.Security.Claims;
using EShop.Billing;
using EShop.Billing.Checkouts;
using EShop.Catalog;
using EShop.Sales;
using EShop.Sales.Orders;
using EShop.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace EShop.Tests;

/// <summary>Who and what the tests are about.</summary>
internal static class Shop
{
    public static readonly CustomerId Customer = CustomerId.New();

    public static readonly ClaimsPrincipal AsCustomer = TestUser.Of(Customer.Value.ToString(), "customer");

    public static readonly ClaimsPrincipal AsCashier = TestUser.InRole("cashier");

    public static readonly DateTimeOffset Now = new(2030, 1, 7, 9, 0, 0, TimeSpan.Zero);

    public static readonly Address Address = new("1 Main St", "Khartoum");

    public static readonly Sku Tea = Sku.Create("TEA");

    public static readonly OrderLine Line = new(ProductId.New(), Tea, "Tea, 100 g", Quantity.Create(2), Money.Create(5m));

    public static Task<TestApp<ShopDb>> StartAsync(IPaymentGateway? gateway = null) => TestApp<ShopDb>.StartAsync(majal => majal.Module<BillingModule>(), services =>
    {
        if (gateway is not null) services.AddSingleton(gateway);
    });

    /// <summary>Tea for 5, ten of it.</summary>
    public static Task<Product.Listed> GivenTeaAsync(this TestApp<ShopDb> app) => app.GivenAsync(Product.Create(ProductName.Create("Tea"))
        .Then(tea => tea.AddVariant(Tea, ProductName.Create("100 g"), Money.Create(5m)))
        .Then(tea => tea.Receive(Tea, Quantity.Create(10), Now)));

    public static async Task<OrderId> PlaceAsync(this TestApp<ShopDb> app, int quantity = 2) =>
        (await app.WhenAsync(new PlaceOrder.Request(Address, NonEmptyList.Of(new PlaceOrder.Item(Tea, Quantity.Create(quantity)))), AsCustomer)).Created<OrderId>();
}
