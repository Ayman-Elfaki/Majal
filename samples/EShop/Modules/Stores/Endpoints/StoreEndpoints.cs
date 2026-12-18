using EShop.Modules.Stores.Entities;
using EShop.Modules.Stores.Services;
using EShop.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Wolverine.Http;

namespace EShop.Modules.Stores.Endpoints;

public static class StoreEndpoints
{
    public sealed record CreateStoreRequest(
        string Name,
        LocalizedText DisplayName,
        StoreTier Tier,
        StoreMetadata? Metadata,
        string? WebhookSecret);

    public sealed record CreateAnnouncementRequest(
        Guid? StoreId,
        LocalizedText Title,
        Localized<string?>? Summary);

    [Tags("Stores")]
    [WolverinePost("/stores")]
    public static async Task<IResult> CreateStore(
        CreateStoreRequest request,
        [FromServices] EShopDbContext db,
        CancellationToken ct)
    {
        var store = Store.Create(
            request.Name,
            request.DisplayName,
            request.Tier,
            request.Metadata ?? StoreMetadata.Empty,
            request.WebhookSecret);

        await db.Stores.EnsureUniqueAsync(
            s => s.Name == store.Name,
            except: null,
            message: "A store with this name already exists.",
            code: "duplicate_store_name",
            cancellationToken: ct);

        db.Stores.Add(store);
        await db.SaveChangesAsync(ct);

        return Results.Created($"/stores/{store.Id}", new
        {
            store.Id,
            store.Name,
            store.DisplayName,
            store.Tier,
            store.Metadata,
            store.WebhookSecret,
            store.CreatedAt
        });
    }

    [Tags("Stores")]
    [WolverineGet("/stores")]
    public static async Task<IResult> ListStores(
        [FromServices] EShopDbContext db,
        CancellationToken ct)
    {
        var stores = await db.Stores.AsNoTracking().OrderBy(s => s.Name).ToListAsync(ct);
        return Results.Ok(stores.Select(s => new
        {
            s.Id,
            s.Name,
            s.DisplayName,
            s.Tier,
            s.Metadata,
            s.WebhookSecret,
            s.CreatedAt
        }));
    }

    [Tags("Stores")]
    [WolverinePost("/announcements")]
    public static async Task<IResult> CreateAnnouncement(
        CreateAnnouncementRequest request,
        [FromServices] EShopDbContext db,
        CancellationToken ct)
    {
        var announcement = Announcement.Create(
            request.StoreId,
            request.Title,
            request.Summary);

        await db.EnsureReferencesExistAsync(announcement, ct);

        db.Announcements.Add(announcement);
        await db.SaveChangesAsync(ct);

        return Results.Created($"/announcements/{announcement.Id}", new
        {
            announcement.Id,
            announcement.StoreId,
            announcement.Title,
            announcement.Summary,
            announcement.CreatedAt
        });
    }

    [Tags("Stores")]
    [WolverineGet("/announcements")]
    public static async Task<IResult> ListAnnouncements(
        [FromServices] EShopDbContext db,
        CancellationToken ct)
    {
        var announcements = await db.Announcements
            .AsNoTracking()
            .VisibleOrGlobal(db.Scope)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

        return Results.Ok(announcements.Select(a => new
        {
            a.Id,
            a.StoreId,
            a.Title,
            a.Summary,
            a.CreatedAt
        }));
    }

    public sealed record SaveStorefrontSettingsRequest(bool AcceptingOrders, int MaxCartItems, uint? ExpectedVersion);

    [Tags("Stores")]
    [WolverineGet("/stores/settings")]
    public static async Task<IResult> GetStorefrontSettings(
        [FromQuery] Guid? storeId,
        [FromServices] StoreSettingsStore settings,
        CancellationToken ct)
    {
        var result = await settings.GetForEditAsync<StorefrontSettings>(ct, storeId);
        return Results.Ok(new
        {
            result.Values.AcceptingOrders,
            result.Values.MaxCartItems,
            result.Version,
            result.IsOverridden,
            result.UpdatedAt
        });
    }

    [Tags("Stores")]
    [WolverinePut("/stores/settings")]
    public static async Task<IResult> SaveStorefrontSettings(
        SaveStorefrontSettingsRequest request,
        [FromQuery] Guid? storeId,
        [FromServices] StoreSettingsStore settings,
        [FromServices] EShopDbContext db,
        CancellationToken ct)
    {
        var saved = await settings.SaveAsync(
            new StorefrontSettings(request.AcceptingOrders, request.MaxCartItems),
            ct,
            request.ExpectedVersion,
            storeId);
        await db.SaveChangesAsync(ct);

        var updated = await settings.GetForEditAsync<StorefrontSettings>(ct, storeId);
        return Results.Ok(new
        {
            saved.AcceptingOrders,
            saved.MaxCartItems,
            updated.Version,
            updated.IsOverridden,
            updated.UpdatedAt
        });
    }
}
