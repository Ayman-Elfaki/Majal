namespace EShop.Modules.Stores.Entities;

[Settings("storefront", Scoped = true)]
public sealed record StorefrontSettings(bool AcceptingOrders = true, int MaxCartItems = 20)
{
    public void Validate() =>
        Guard.Positive(MaxCartItems, nameof(MaxCartItems), "invalid_max_cart_items");
}
