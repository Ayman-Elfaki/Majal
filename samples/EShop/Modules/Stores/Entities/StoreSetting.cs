namespace EShop.Modules.Stores.Entities;

public sealed class StoreSetting : ModuleSettingRecord<Guid?>
{
    private StoreSetting()
    {
    }

    private StoreSetting(string sectionKey, Guid? scopeKey, string payloadJson)
        : base(sectionKey, scopeKey, payloadJson)
    {
    }

    public static StoreSetting Create(string sectionKey, Guid? scopeKey, string payloadJson) =>
        new(sectionKey, scopeKey, payloadJson);
}
