using EShop.Modules.Stores.Entities;
using EShop.Persistence;

namespace EShop.Modules.Stores.Services;

public sealed class StoreSettingsStore(EShopDbContext db)
    : ModuleSettingsStore<StoreSetting, Guid?>(db, "stores")
{
    protected override StoreSetting CreateEntity(string sectionKey, Guid? scopeKey, string payloadJson) =>
        StoreSetting.Create(sectionKey, scopeKey, payloadJson);
}
