using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Majal;

#nullable enable

/// <summary>Supplies the <see cref="DbContext"/> used by <see cref="MajalSettings{T}"/>.</summary>
public interface IMajalSettingsContext
{
    /// <summary>Gets the active database context.</summary>
    DbContext DbContext { get; }
}

/// <summary>Default <see cref="IMajalSettingsContext"/> wrapping a <see cref="DbContext"/>.</summary>
public sealed class MajalSettingsContext(DbContext dbContext) : IMajalSettingsContext
{
    /// <inheritdoc />
    public DbContext DbContext { get; } = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
}

/// <summary>Configures which <see cref="DbContext"/> backs <see cref="ISettings{T}"/>.</summary>
public static class MajalSettingsBuilderExtensions
{
    /// <summary>
    /// Selects <typeparamref name="TContext"/> as the database context backing <see cref="ISettings{T}"/>.
    /// Assemblies with a single <see cref="DbContext"/> are bound automatically without calling this method.
    /// </summary>
    public static IMajalBuilder UseSettingsDbContext<TContext>(this IMajalBuilder builder)
        where TContext : DbContext
    {
        if (builder is null) throw new ArgumentNullException(nameof(builder));

        builder.Services.Replace(ServiceDescriptor.Scoped<IMajalSettingsContext>(
            static sp => new MajalSettingsContext(sp.GetRequiredService<TContext>())));
        return builder;
    }
}

/// <summary>
/// Default EF Core implementation of <see cref="ISettings{T}"/> backed by the single <see cref="MajalSettingEntry"/>
/// table, using source-generated <see cref="ISettingsDefinition{T}"/> with zero runtime reflection.
/// </summary>
/// <typeparam name="T">The settings class or record type.</typeparam>
public sealed class MajalSettings<T> : ISettings<T>
    where T : class
{
    private static readonly JsonSerializerOptions DefaultJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly DbContext _db;
    private readonly ISettingsDefinition<T> _definition;
    private readonly IMajalSettingsCache? _cache;
    private readonly JsonSerializerOptions _jsonOptions;

    /// <summary>Initializes a new <see cref="MajalSettings{T}"/> instance.</summary>
    public MajalSettings(
        IMajalSettingsContext context,
        ISettingsDefinition<T> definition,
        IMajalSettingsCache? cache = null,
        JsonSerializerOptions? jsonOptions = null)
    {
        _db = (context ?? throw new ArgumentNullException(nameof(context))).DbContext;
        _definition = definition ?? throw new ArgumentNullException(nameof(definition));
        _cache = cache;
        _jsonOptions = jsonOptions ?? DefaultJsonOptions;
    }

    /// <inheritdoc />
    public async Task<T> GetAsync(CancellationToken ct = default, string? scopeKey = null, Func<T>? fallback = null)
    {
        var effectiveScope = _definition.SupportsScopeOverride
            ? NormalizeScope(scopeKey) ?? ResolveAmbientScope()
            : null;
        var cacheKey = CacheKey(effectiveScope);

        if (_cache is not null)
            return await _cache.GetOrCreateAsync(cacheKey, token => LoadAsync(effectiveScope, fallback, token), ct).ConfigureAwait(false);

        return await LoadAsync(effectiveScope, fallback, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<VersionedSetting<T>> GetForEditAsync(CancellationToken ct = default, string? scopeKey = null, Func<T>? fallback = null)
    {
        var normalizedScope = NormalizeScope(scopeKey);
        if (normalizedScope is not null)
            Guard.Against(!_definition.SupportsScopeOverride, $"Settings section '{_definition.SectionKey}' does not support scope overrides.");

        var rows = await QueryRowsAsync(normalizedScope, ct).ConfigureAwait(false);
        var globalRow = rows.FirstOrDefault(r => r.ScopeKey is null);

        if (normalizedScope is not null)
        {
            var scopedRow = rows.FirstOrDefault(r => string.Equals(r.ScopeKey, normalizedScope, StringComparison.Ordinal));
            if (scopedRow is not null)
                return new VersionedSetting<T>(Deserialize(scopedRow, fallback), scopedRow.Version, IsOverridden: true, scopedRow.UpdatedAt);

            return new VersionedSetting<T>(Deserialize(globalRow, fallback), Version: 0, IsOverridden: false, UpdatedAt: null);
        }

        return globalRow is not null
            ? new VersionedSetting<T>(Deserialize(globalRow, fallback), globalRow.Version, IsOverridden: false, globalRow.UpdatedAt)
            : new VersionedSetting<T>(fallback?.Invoke() ?? _definition.CreateDefault(), Version: 0, IsOverridden: false, UpdatedAt: null);
    }

    /// <inheritdoc />
    public async Task<T> SaveAsync(T values, CancellationToken ct = default, uint? expectedVersion = null, string? scopeKey = null)
    {
        if (values is null) throw new ArgumentNullException(nameof(values));

        var normalizedScope = NormalizeScope(scopeKey);
        if (normalizedScope is not null)
            Guard.Against(!_definition.SupportsScopeOverride, $"Settings section '{_definition.SectionKey}' does not support scope overrides.");

        var validated = _definition.Validate(values);
        var payloadJson = JsonSerializer.Serialize(validated, _jsonOptions);
        var module = _definition.Module;
        var sectionKey = _definition.SectionKey;

        var existing = await _db.Set<MajalSettingEntry>()
            .FirstOrDefaultAsync(x => x.Module == module && x.SectionKey == sectionKey && x.ScopeKey == normalizedScope, ct)
            .ConfigureAwait(false);

        if (existing is null)
        {
            if (expectedVersion is > 0)
            {
                throw new DbUpdateConcurrencyException(
                    $"Settings section '{module}:{sectionKey}' version mismatch (expected {expectedVersion}, current 0).");
            }

            _db.Set<MajalSettingEntry>().Add(MajalSettingEntry.Create(module, sectionKey, normalizedScope, payloadJson));
        }
        else
        {
            AssertVersion(existing, expectedVersion);
            existing.ReplacePayload(payloadJson);
        }

        ScheduleInvalidation(normalizedScope);
        return validated;
    }

    /// <inheritdoc />
    public async Task<bool> DeleteOverrideAsync(string scopeKey, CancellationToken ct = default, uint? expectedVersion = null)
    {
        var normalizedScope = Guard.NotBlank(scopeKey, nameof(scopeKey));
        Guard.Against(!_definition.SupportsScopeOverride, $"Settings section '{_definition.SectionKey}' does not support scope overrides.");

        var module = _definition.Module;
        var sectionKey = _definition.SectionKey;
        var existing = await _db.Set<MajalSettingEntry>()
            .FirstOrDefaultAsync(x => x.Module == module && x.SectionKey == sectionKey && x.ScopeKey == normalizedScope, ct)
            .ConfigureAwait(false);

        if (existing is null) return false;

        AssertVersion(existing, expectedVersion);
        _db.Set<MajalSettingEntry>().Remove(existing);
        ScheduleInvalidation(normalizedScope);
        return true;
    }

    private async Task<T> LoadAsync(string? effectiveScope, Func<T>? fallback, CancellationToken ct)
    {
        var rows = await QueryRowsAsync(effectiveScope, ct).ConfigureAwait(false);
        var chosen = (effectiveScope is not null ? rows.FirstOrDefault(r => string.Equals(r.ScopeKey, effectiveScope, StringComparison.Ordinal)) : null)
            ?? rows.FirstOrDefault(r => r.ScopeKey is null);
        return Deserialize(chosen, fallback);
    }

    private Task<List<MajalSettingEntry>> QueryRowsAsync(string? scopeKey, CancellationToken ct)
    {
        var module = _definition.Module;
        var sectionKey = _definition.SectionKey;
        return _db.Set<MajalSettingEntry>()
            .AsNoTracking()
            .Where(x => x.Module == module && x.SectionKey == sectionKey && (x.ScopeKey == null || (scopeKey != null && x.ScopeKey == scopeKey)))
            .ToListAsync(ct);
    }

    private string? ResolveAmbientScope()
    {
        foreach (var iface in _db.GetType().GetInterfaces())
        {
            if (!iface.IsGenericType || iface.GetGenericTypeDefinition() != typeof(IScopedDbContext<>))
                continue;

            var scope = iface.GetProperty(nameof(IScopedDbContext<object>.Scope))?.GetValue(_db);
            if (scope is null) continue;

            var scopeType = scope.GetType();
            var isRestricted = scopeType.GetProperty("IsRestricted")?.GetValue(scope) as bool?;
            if (isRestricted != true) return null;

            var keys = scopeType.GetProperty("Keys")?.GetValue(scope) as System.Collections.ICollection;
            if (keys is not { Count: 1 }) return null;

            var enumerator = keys.GetEnumerator();
            if (!enumerator.MoveNext() || enumerator.Current is null) return null;

            return enumerator.Current is Guid g ? g.ToString("N") : enumerator.Current.ToString();
        }

        return null;
    }

    private void ScheduleInvalidation(string? scopeKey)
    {
        if (_cache is null) return;
        var key = CacheKey(scopeKey);
        var cache = _cache;
        _db.AfterCommit(token => cache.InvalidateAsync(key, token));
    }

    private string CacheKey(string? scopeKey) =>
        $"{_definition.Module}:{_definition.SectionKey}:{scopeKey ?? "global"}";

    private static string? NormalizeScope(string? scopeKey) =>
        string.IsNullOrWhiteSpace(scopeKey) ? null : scopeKey.Trim();

    private void AssertVersion(MajalSettingEntry entry, uint? expectedVersion)
    {
        if (expectedVersion is { } expected && entry.Version != expected)
        {
            throw new DbUpdateConcurrencyException(
                $"Settings section '{_definition.Module}:{_definition.SectionKey}' version mismatch (expected {expected}, current {entry.Version}).");
        }
    }

    private T Deserialize(MajalSettingEntry? entry, Func<T>? fallback)
    {
        if (entry is null)
            return fallback?.Invoke() ?? _definition.CreateDefault();

        return JsonSerializer.Deserialize<T>(entry.PayloadJson, _jsonOptions)
            ?? (fallback?.Invoke() ?? _definition.CreateDefault());
    }
}
