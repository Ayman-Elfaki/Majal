namespace EShop.Modules.Stores.Entities;

/// <summary>
/// Stored as its integer value via <see cref="StoredAsNumberAttribute"/> (contrast with <c>OrderStatus</c>,
/// which Majal stores as its member name by default).
/// </summary>
[StoredAsNumber]
public enum StoreTier
{
    Standard = 0,
    Flagship = 1,
    Outlet = 2
}

/// <summary>Arbitrary metadata stored as one JSON column via <c>HasJsonConversion()</c>.</summary>
public sealed record StoreMetadata(string Region, bool SupportsPickup)
{
    public static StoreMetadata Empty { get; } = new("global", false);
}

/// <summary>
/// A storefront that acts as a scope root (<see cref="ScopeRootAttribute"/>): restricted callers only see and change
/// the stores listed in their <c>X-Store-Id</c> header, and only unrestricted callers can create stores.
/// </summary>
[Entity<Guid>, ScopeRoot, Auditable, Cached("stores")]
public partial class Store
{
    public string Name { get; private set; } = string.Empty;

    /// <summary>Inline localized display name stored as one JSON column via <see cref="LocalizedText"/>.</summary>
    public LocalizedText DisplayName { get; private set; } = null!;

    /// <summary>Encrypted at rest using ASP.NET Core Data Protection via <see cref="ProtectedAttribute"/>.</summary>
    [Protected(Purpose = "Store.WebhookSecret")]
    public string? WebhookSecret { get; private set; }

    public StoreTier Tier { get; private set; }

    public StoreMetadata Metadata { get; private set; } = StoreMetadata.Empty;

    public static Store Create(
        string name,
        LocalizedText displayName,
        StoreTier tier,
        StoreMetadata metadata,
        string? webhookSecret = null)
    {
        Guard.Against(string.IsNullOrWhiteSpace(name), "Store name is required.", "store_name_required");
        return new Store
        {
            Name = name.Trim(),
            DisplayName = displayName,
            Tier = tier,
            Metadata = metadata,
            WebhookSecret = webhookSecret
        };
    }

    public void RotateWebhookSecret(string secret)
    {
        Guard.Against(string.IsNullOrWhiteSpace(secret), "Webhook secret is required.", "webhook_secret_required");
        WebhookSecret = secret;
    }
}
