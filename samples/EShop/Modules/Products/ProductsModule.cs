using EShop.Modules.Categories;

namespace EShop.Modules.Products;

[Module(Schema = "catalog", DependsOn = [typeof(CategoriesModule)])]
public sealed class ProductsModule : IMajalModule
{
    public static void ConfigureServices(IServiceCollection services)
    {
    }
}
