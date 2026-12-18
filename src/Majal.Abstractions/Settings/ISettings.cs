using System;
using System.Threading;
using System.Threading.Tasks;

namespace Majal;

/// <summary>A settings section paired with its optimistic concurrency version and override metadata.</summary>
public sealed record VersionedSetting<T>(T Values, uint Version, bool IsOverridden, DateTimeOffset? UpdatedAt);

/// <summary>
/// Injects a single strongly-typed, database-backed settings section declared with <see cref="SettingsAttribute"/>.
/// </summary>
/// <typeparam name="T">The settings class or record type.</typeparam>
public interface ISettings<T>
    where T : class
{
    /// <summary>Reads the effective settings value (<c>scope ?? global ?? default</c>).</summary>
    Task<T> GetAsync(CancellationToken ct = default, string? scopeKey = null, Func<T>? fallback = null);

    /// <summary>Reads the settings section together with its version and override metadata for editing.</summary>
    Task<VersionedSetting<T>> GetForEditAsync(CancellationToken ct = default, string? scopeKey = null, Func<T>? fallback = null);

    /// <summary>Validates, stages the save in the current <c>DbContext</c>, and schedules post-commit cache invalidation.</summary>
    Task<T> SaveAsync(T values, CancellationToken ct = default, uint? expectedVersion = null, string? scopeKey = null);

    /// <summary>Stages deletion of a scope override row if present and schedules post-commit cache invalidation.</summary>
    Task<bool> DeleteOverrideAsync(string scopeKey, CancellationToken ct = default, uint? expectedVersion = null);
}

/// <summary>
/// Convenience extensions for <see cref="ISettings{T}"/> using <see cref="Guid"/> scope identifiers.
/// </summary>
public static class MajalSettingsExtensions
{
    /// <summary>Reads the effective settings value for an optional <see cref="Guid"/> scope.</summary>
    public static Task<T> GetAsync<T>(this ISettings<T> settings, CancellationToken ct, Guid? scopeKey, Func<T>? fallback = null)
        where T : class =>
        (settings ?? throw new ArgumentNullException(nameof(settings))).GetAsync(ct, FormatGuid(scopeKey), fallback);

    /// <summary>Reads the settings section and version metadata for an optional <see cref="Guid"/> scope.</summary>
    public static Task<VersionedSetting<T>> GetForEditAsync<T>(this ISettings<T> settings, CancellationToken ct, Guid? scopeKey, Func<T>? fallback = null)
        where T : class =>
        (settings ?? throw new ArgumentNullException(nameof(settings))).GetForEditAsync(ct, FormatGuid(scopeKey), fallback);

    /// <summary>Validates and stages saving the settings section for an optional <see cref="Guid"/> scope.</summary>
    public static Task<T> SaveAsync<T>(this ISettings<T> settings, T values, CancellationToken ct, uint? expectedVersion, Guid? scopeKey)
        where T : class =>
        (settings ?? throw new ArgumentNullException(nameof(settings))).SaveAsync(values, ct, expectedVersion, FormatGuid(scopeKey));

    /// <summary>Stages deletion of a <see cref="Guid"/> scope override row if present.</summary>
    public static Task<bool> DeleteOverrideAsync<T>(this ISettings<T> settings, Guid scopeKey, CancellationToken ct = default, uint? expectedVersion = null)
        where T : class
    {
        if (settings is null) throw new ArgumentNullException(nameof(settings));
        Guard.NotEmpty(scopeKey, "Scope key");
        return settings.DeleteOverrideAsync(scopeKey.ToString("N"), ct, expectedVersion);
    }

    private static string? FormatGuid(Guid? scopeKey) =>
        scopeKey is { } g && g != Guid.Empty ? g.ToString("N") : null;
}

/// <summary>
/// Source-generated metadata, default factory, and validator for a <see cref="SettingsAttribute"/> type.
/// </summary>
/// <typeparam name="T">The settings class or record type.</typeparam>
public interface ISettingsDefinition<T>
    where T : class
{
    /// <summary>Gets the owning module name.</summary>
    string Module { get; }

    /// <summary>Gets the normalized lowercase section key.</summary>
    string SectionKey { get; }

    /// <summary>Gets whether per-scope overrides are enabled.</summary>
    bool SupportsScopeOverride { get; }

    /// <summary>Creates the default value used before a row is saved.</summary>
    T CreateDefault();

    /// <summary>Validates and optionally normalizes <paramref name="values"/> before persistence.</summary>
    T Validate(T values);
}

/// <summary>
/// Optional cache used by <c>MajalSettings&lt;T&gt;</c> to cache resolved settings and invalidate them after commit.
/// </summary>
public interface IMajalSettingsCache
{
    /// <summary>Returns the cached value for <paramref name="key"/>, or creates and caches it with <paramref name="factory"/>.</summary>
    Task<T> GetOrCreateAsync<T>(string key, Func<CancellationToken, Task<T>> factory, CancellationToken ct);

    /// <summary>Removes the cached value for <paramref name="key"/>.</summary>
    Task InvalidateAsync(string key, CancellationToken ct);
}
