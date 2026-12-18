using System.ComponentModel;

namespace EShop.Modules.Stores.Entities;

[SettingSection("storefront", SupportsScopeOverride = true)]
[ImmutableObject(true)]
public sealed record StorefrontSettings(bool AcceptingOrders, int MaxCartItems) : ISettingSection<StorefrontSettings>
{
    public static StorefrontSettings Default => new(true, 20);

    public StorefrontSettings Validated()
    {
        Guard.Positive(MaxCartItems, nameof(MaxCartItems), "invalid_max_cart_items");
        return this;
    }
}
