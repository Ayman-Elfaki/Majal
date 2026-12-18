using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Majal;

#nullable enable

/// <summary>A settings section paired with its optimistic concurrency version and override metadata.</summary>
public sealed record VersionedSetting<T>(T Values, uint Version, bool IsOverridden, DateTimeOffset? UpdatedAt);

/// <summary>
/// Optional cache used by <see cref="ModuleSettingsStore{TEntity, TScopeKey}"/> to cache resolved module settings and
/// invalidate them after commit.
/// </summary>
public interface IMajalSettingsCache
{
    /// <summary>Returns the cached value for <paramref name="key"/>, or creates and caches it with <paramref name="factory"/>.</summary>
    Task<T> GetOrCreateAsync<T>(string key, Func<CancellationToken, Task<T>> factory, CancellationToken ct);

    /// <summary>Removes the cached value for <paramref name="key"/>.</summary>
    Task InvalidateAsync(string key, CancellationToken ct);
}

/// <summary>
/// Shared typed settings repository for a module's <c>settings</c> table. Handles global and optional per-scope
/// overrides (<c>scope ?? global ?? default</c>), <see cref="ISettingSection{TSelf}.Validated"/> checks, optimistic
/// concurrency (<c>expectedVersion</c>), and optional post-commit cache invalidation.
/// </summary>
public abstract class ModuleSettingsStore<TEntity, TScopeKey>
    where TEntity : ModuleSettingRecord<TScopeKey>
{
    private static readonly JsonSerializerOptions DefaultJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly string _moduleKey;
    private readonly IMajalSettingsCache? _cache;
    private readonly JsonSerializerOptions _jsonOptions;

    /// <summary>Initializes a new settings store for <paramref name="moduleKey"/>.</summary>
    protected ModuleSettingsStore(
        DbContext db,
        string moduleKey,
        IMajalSettingsCache? cache = null,
        JsonSerializerOptions? jsonOptions = null)
    {
        Db = db ?? throw new ArgumentNullException(nameof(db));
        _moduleKey = Guard.NotBlank(moduleKey, nameof(moduleKey)).ToLowerInvariant();
        _cache = cache;
        _jsonOptions = jsonOptions ?? DefaultJsonOptions;
    }

    /// <summary>Gets the underlying database context.</summary>
    protected DbContext Db { get; }

    /// <summary>Creates a new persisted settings row entity for the module.</summary>
    protected abstract TEntity CreateEntity(string sectionKey, TScopeKey? scopeKey, string payloadJson);

    /// <summary>Optional hook to verify that a non-default <paramref name="scopeKey"/> exists before saving an override.</summary>
    protected virtual Task ValidateScopeAsync(TScopeKey scopeKey, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Optional hook to acquire an application/advisory lock before inserting a missing settings row.</summary>
    protected virtual Task AcquireLockAsync(string sectionKey, TScopeKey? scopeKey, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Reads the effective settings value for <typeparamref name="TSection"/> (<c>scope ?? global ?? default</c>).</summary>
    public async Task<TSection> GetAsync<TSection>(
        CancellationToken ct,
        TScopeKey? scopeKey = default,
        Func<TSection>? fallback = null)
        where TSection : class
    {
        var meta = SectionMeta<TSection>.Instance;
        var hasScope = meta.SupportsScopeOverride && !IsNullOrDefault(scopeKey);
        var effectiveScope = hasScope ? scopeKey : default;
        var cacheKey = CacheKey(meta.Key, hasScope, effectiveScope);

        if (_cache is not null)
            return await _cache.GetOrCreateAsync(cacheKey, token => LoadAsync(meta, hasScope, effectiveScope, fallback, token), ct).ConfigureAwait(false);

        return await LoadAsync(meta, hasScope, effectiveScope, fallback, ct).ConfigureAwait(false);
    }

    /// <summary>Reads the settings section together with its version and override metadata for editing.</summary>
    public async Task<VersionedSetting<TSection>> GetForEditAsync<TSection>(
        CancellationToken ct,
        TScopeKey? scopeKey = default,
        Func<TSection>? fallback = null)
        where TSection : class
    {
        var meta = SectionMeta<TSection>.Instance;
        var hasScope = !IsNullOrDefault(scopeKey);
        if (hasScope)
            Guard.Against(!meta.SupportsScopeOverride, $"Settings section '{meta.Key}' does not support scope overrides.");

        var rows = await QuerySectionRowsAsync(meta.Key, hasScope, scopeKey, ct).ConfigureAwait(false);
        var globalRow = rows.FirstOrDefault(r => IsNullOrDefault(r.ScopeKey));

        if (hasScope)
        {
            var scopedRow = rows.FirstOrDefault(r => ScopesEqual(r.ScopeKey, scopeKey));
            if (scopedRow is not null)
                return new VersionedSetting<TSection>(Deserialize(meta, scopedRow, fallback), scopedRow.Version, IsOverridden: true, scopedRow.UpdatedAt);

            return new VersionedSetting<TSection>(Deserialize(meta, globalRow, fallback), Version: 0, IsOverridden: false, UpdatedAt: null);
        }

        return globalRow is not null
            ? new VersionedSetting<TSection>(Deserialize(meta, globalRow, fallback), globalRow.Version, IsOverridden: false, globalRow.UpdatedAt)
            : new VersionedSetting<TSection>(fallback?.Invoke() ?? meta.CreateDefault(), Version: 0, IsOverridden: false, UpdatedAt: null);
    }

    /// <summary>Validates, persists, and schedules post-commit cache invalidation for <typeparamref name="TSection"/>.</summary>
    public async Task<TSection> SaveAsync<TSection>(
        TSection values,
        CancellationToken ct,
        uint? expectedVersion = null,
        TScopeKey? scopeKey = default)
        where TSection : class
    {
        if (values is null) throw new ArgumentNullException(nameof(values));

        var meta = SectionMeta<TSection>.Instance;
        var hasScope = !IsNullOrDefault(scopeKey);
        if (hasScope)
        {
            Guard.Against(!meta.SupportsScopeOverride, $"Settings section '{meta.Key}' does not support scope overrides.");
            await ValidateScopeAsync(scopeKey!, ct).ConfigureAwait(false);
        }

        var validated = meta.Validate(values);
        var payloadJson = JsonSerializer.Serialize(validated, _jsonOptions);

        var existing = await FindTrackedRowAsync(meta.Key, hasScope, scopeKey, ct).ConfigureAwait(false);
        if (existing is null)
        {
            await AcquireLockAsync(meta.Key, hasScope ? scopeKey : default, ct).ConfigureAwait(false);
            existing = await FindTrackedRowAsync(meta.Key, hasScope, scopeKey, ct).ConfigureAwait(false);
        }

        if (existing is null)
        {
            if (expectedVersion is > 0)
            {
                throw new DbUpdateConcurrencyException(
                    $"Settings section '{meta.Key}' version mismatch (expected {expectedVersion}, current 0).");
            }

            Db.Set<TEntity>().Add(CreateEntity(meta.Key, hasScope ? scopeKey : default, payloadJson));
        }
        else
        {
            AssertVersion(meta.Key, existing, expectedVersion);
            existing.ReplacePayload(payloadJson);
        }

        ScheduleInvalidation(meta.Key, hasScope, scopeKey);
        return validated;
    }

    /// <summary>Deletes a scope override row for <typeparamref name="TSection"/> if present.</summary>
    public async Task<bool> DeleteScopeOverrideAsync<TSection>(
        TScopeKey scopeKey,
        CancellationToken ct,
        uint? expectedVersion = null)
        where TSection : class
    {
        var meta = SectionMeta<TSection>.Instance;
        Guard.Against(IsNullOrDefault(scopeKey), "Scope key is required.");
        Guard.Against(!meta.SupportsScopeOverride, $"Settings section '{meta.Key}' does not support scope overrides.");

        var existing = await FindTrackedRowAsync(meta.Key, hasScope: true, scopeKey, ct).ConfigureAwait(false);
        if (existing is null) return false;

        AssertVersion(meta.Key, existing, expectedVersion);
        Db.Set<TEntity>().Remove(existing);
        ScheduleInvalidation(meta.Key, hasScope: true, scopeKey);
        return true;
    }

    private async Task<TSection> LoadAsync<TSection>(
        SectionMeta<TSection> meta,
        bool hasScope,
        TScopeKey? effectiveScope,
        Func<TSection>? fallback,
        CancellationToken ct)
        where TSection : class
    {
        var rows = await QuerySectionRowsAsync(meta.Key, hasScope, effectiveScope, ct).ConfigureAwait(false);
        var chosen = (hasScope ? rows.FirstOrDefault(r => ScopesEqual(r.ScopeKey, effectiveScope)) : null)
            ?? rows.FirstOrDefault(r => IsNullOrDefault(r.ScopeKey));
        return Deserialize(meta, chosen, fallback);
    }

    private async Task<List<TEntity>> QuerySectionRowsAsync(
        string sectionKey,
        bool hasScope,
        TScopeKey? scopeKey,
        CancellationToken ct)
    {
        var rows = await Db.Set<TEntity>()
            .IgnoreQueryFilters(MajalQueryFilters.ScopeOnly)
            .AsNoTracking()
            .Where(x => x.SectionKey == sectionKey)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return rows
            .Where(r => IsNullOrDefault(r.ScopeKey) || (hasScope && ScopesEqual(r.ScopeKey, scopeKey)))
            .ToList();
    }

    private async Task<TEntity?> FindTrackedRowAsync(
        string sectionKey,
        bool hasScope,
        TScopeKey? scopeKey,
        CancellationToken ct)
    {
        var predicate = BuildSectionAndScopePredicate(sectionKey, hasScope ? scopeKey : default);
        return await Db.Set<TEntity>()
            .IgnoreQueryFilters(MajalQueryFilters.ScopeOnly)
            .FirstOrDefaultAsync(predicate, ct)
            .ConfigureAwait(false);
    }

    private static Expression<Func<TEntity, bool>> BuildSectionAndScopePredicate(string sectionKey, TScopeKey? scopeKey)
    {
        var param = Expression.Parameter(typeof(TEntity), "x");
        var sectionMatch = Expression.Equal(
            Expression.Property(param, nameof(ModuleSettingRecord<TScopeKey>.SectionKey)),
            Expression.Constant(sectionKey, typeof(string)));
        var scopeProp = Expression.Property(param, nameof(ModuleSettingRecord<TScopeKey>.ScopeKey));
        var scopeValue = IsNullOrDefault(scopeKey)
            ? Expression.Constant(default(TScopeKey), typeof(TScopeKey))
            : Expression.Constant(scopeKey, typeof(TScopeKey));
        var scopeMatch = Expression.Equal(scopeProp, scopeValue);
        return Expression.Lambda<Func<TEntity, bool>>(Expression.AndAlso(sectionMatch, scopeMatch), param);
    }

    private void ScheduleInvalidation(string sectionKey, bool hasScope, TScopeKey? scopeKey)
    {
        if (_cache is null) return;
        var key = CacheKey(sectionKey, hasScope, scopeKey);
        var cache = _cache;
        Db.AfterCommit(token => cache.InvalidateAsync(key, token));
    }

    private string CacheKey(string sectionKey, bool hasScope, TScopeKey? scopeKey) =>
        $"{_moduleKey}:{sectionKey}:{(hasScope ? FormatScope(scopeKey!) : "global")}";

    private static string FormatScope(TScopeKey scopeKey) =>
        scopeKey is Guid g ? g.ToString("N") : scopeKey?.ToString() ?? "global";

    private static bool IsNullOrDefault(TScopeKey? value) =>
        value is null || EqualityComparer<TScopeKey>.Default.Equals(value, default!);

    private static bool ScopesEqual(TScopeKey? left, TScopeKey? right) =>
        EqualityComparer<TScopeKey>.Default.Equals(left!, right!);

    private static void AssertVersion(string sectionKey, TEntity entity, uint? expectedVersion)
    {
        if (expectedVersion is { } expected && entity.Version != expected)
        {
            throw new DbUpdateConcurrencyException(
                $"Settings section '{sectionKey}' version mismatch (expected {expected}, current {entity.Version}).");
        }
    }

    private TSection Deserialize<TSection>(SectionMeta<TSection> meta, TEntity? record, Func<TSection>? fallback)
        where TSection : class
    {
        if (record is null)
            return fallback?.Invoke() ?? meta.CreateDefault();

        return JsonSerializer.Deserialize<TSection>(record.PayloadJson, _jsonOptions)
            ?? (fallback?.Invoke() ?? meta.CreateDefault());
    }

    private sealed class SectionMeta<TSection>
        where TSection : class
    {
        public static readonly SectionMeta<TSection> Instance = Create();

        private SectionMeta(string key, bool supportsScopeOverride, Func<TSection> createDefault, Func<TSection, TSection> validate)
        {
            Key = key;
            SupportsScopeOverride = supportsScopeOverride;
            CreateDefault = createDefault;
            Validate = validate;
        }

        public string Key { get; }
        public bool SupportsScopeOverride { get; }
        public Func<TSection> CreateDefault { get; }
        public Func<TSection, TSection> Validate { get; }

        private static SectionMeta<TSection> Create()
        {
            var type = typeof(TSection);
            var attr = type.GetCustomAttribute<SettingSectionAttribute>(inherit: false)
                ?? throw new InvalidOperationException(
                    $"Settings section type '{type.FullName}' must be decorated with [{nameof(SettingSectionAttribute)}].");

            var key = Guard.MaxLength(attr.Key, ModuleSettingRecord.MaxSectionKeyLength, "Section key").ToLowerInvariant();
            var defaultProp = type.GetProperty("Default", BindingFlags.Public | BindingFlags.Static);
            Func<TSection> factory;
            if (defaultProp is not null && typeof(TSection).IsAssignableFrom(defaultProp.PropertyType) && defaultProp.GetMethod is not null)
            {
                factory = () => (TSection)defaultProp.GetValue(null)!;
            }
            else if (type.GetConstructor(Type.EmptyTypes) is not null)
            {
                factory = () => Activator.CreateInstance<TSection>();
            }
            else
            {
                factory = () => throw new InvalidOperationException(
                    $"Settings section type '{type.FullName}' must define a public static 'Default' property or a parameterless constructor.");
            }

            Func<TSection, TSection> validate = static v => v;
            var settingInterface = type.GetInterfaces()
                .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ISettingSection<>));
            if (settingInterface is not null)
            {
                var method = settingInterface.GetMethod("Validated");
                if (method is not null && settingInterface.GetGenericArguments()[0] == type)
                {
                    var map = type.GetInterfaceMap(settingInterface);
                    var targetMethod = map.TargetMethods[Array.IndexOf(map.InterfaceMethods, method)];
                    validate = (Func<TSection, TSection>)targetMethod.CreateDelegate(typeof(Func<TSection, TSection>));
                }
            }

            return new SectionMeta<TSection>(key, attr.SupportsScopeOverride, factory, validate);
        }
    }
}

/// <summary>Convenience settings store for modules using <see cref="ModuleSettingRecord"/> (global or <see cref="string"/> scope).</summary>
public abstract class ModuleSettingsStore<TEntity> : ModuleSettingsStore<TEntity, string>
    where TEntity : ModuleSettingRecord
{
    /// <summary>Initializes a new settings store for <paramref name="moduleKey"/>.</summary>
    protected ModuleSettingsStore(
        DbContext db,
        string moduleKey,
        IMajalSettingsCache? cache = null,
        JsonSerializerOptions? jsonOptions = null)
        : base(db, moduleKey, cache, jsonOptions)
    {
    }
}
