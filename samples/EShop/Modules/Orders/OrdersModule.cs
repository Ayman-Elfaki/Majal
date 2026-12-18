using EShop.Modules.Customers;
using EShop.Modules.Products;

namespace EShop.Modules.Orders;

[Module(Schema = "orders", DependsOn = [typeof(CustomersModule), typeof(ProductsModule)])]
public sealed class OrdersModule : IMajalModule
{
    public static void ConfigureServices(IServiceCollection services)
    {
    }
}
