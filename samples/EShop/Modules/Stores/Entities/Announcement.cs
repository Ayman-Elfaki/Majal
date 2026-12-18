namespace EShop.Modules.Stores.Entities;

/// <summary>
/// A store-specific or global announcement. A <see langword="null"/> <see cref="StoreId"/> means the announcement
/// applies everywhere; restricted callers query with <c>VisibleOrGlobal(db.Scope)</c> to see their stores' rows
/// together with global ones.
/// </summary>
[Entity<Guid>, Auditable, Cached("announcements")]
public partial class Announcement
{
    [ScopeKey]
    [References<Store>]
    public Guid? StoreId { get; private init; }

    public LocalizedText Title { get; private init; } = null!;

    public Localized<string?>? Summary { get; private init; }

    public static Announcement Create(Guid? storeId, LocalizedText title, Localized<string?>? summary = null) =>
        new()
        {
            StoreId = storeId,
            Title = title,
            Summary = summary
        };
}
