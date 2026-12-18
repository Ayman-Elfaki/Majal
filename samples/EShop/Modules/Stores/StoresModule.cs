using EShop.Modules.Stores.Services;

namespace EShop.Modules.Stores;

[Module(Schema = "stores")]
public sealed class StoresModule : IMajalModule
{
    public static void ConfigureServices(IServiceCollection services)
    {
        services.AddScoped<StoreSettingsStore>();
    }
}
