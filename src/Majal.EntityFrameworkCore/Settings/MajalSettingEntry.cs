namespace Majal;

#nullable enable

/// <summary>
/// Built-in persisted row for Majal's <see cref="ISettings{T}"/> feature, storing one JSON settings section keyed by
/// <c>(Module, SectionKey, ScopeKey)</c>. Configured automatically by <see cref="SettingsConvention"/>.
/// </summary>
public sealed class MajalSettingEntry : IEntity<Guid>, IAggregate<IDomainEvent>, IAuditable
{
    /// <summary>Maximum allowed length of <see cref="Module"/>.</summary>
    public const int MaxModuleLength = 80;

    /// <summary>Maximum allowed length of <see cref="SectionKey"/>.</summary>
    public const int MaxSectionKeyLength = 80;

    /// <summary>Maximum allowed length of <see cref="ScopeKey"/>.</summary>
    public const int MaxScopeKeyLength = 128;

    private static readonly IReadOnlyList<IDomainEvent> EmptyEvents = Array.Empty<IDomainEvent>();
    private bool _touched;

    private MajalSettingEntry()
    {
        Module = null!;
        SectionKey = null!;
        PayloadJson = null!;
    }

    private MajalSettingEntry(string module, string sectionKey, string? scopeKey, string payloadJson)
    {
        Id = Guid.CreateVersion7();
        Module = Guard.MaxLength(module, MaxModuleLength, "Module").ToLowerInvariant();
        SectionKey = Guard.MaxLength(sectionKey, MaxSectionKeyLength, "Section key").ToLowerInvariant();
        ScopeKey = NormalizeScope(scopeKey);
        PayloadJson = Guard.NotBlank(payloadJson, "Settings payload");
    }

    /// <summary>Creates a new settings entry row.</summary>
    public static MajalSettingEntry Create(string module, string sectionKey, string? scopeKey, string payloadJson) =>
        new(module, sectionKey, scopeKey, payloadJson);

    /// <inheritdoc />
    public Guid Id { get; private init; }

    /// <summary>Gets the normalized owning module name.</summary>
    public string Module { get; private set; }

    /// <summary>Gets the normalized section key within <see cref="Module"/>.</summary>
    public string SectionKey { get; private set; }

    /// <summary>Gets the optional scope key for an override row, or <see langword="null"/> for global settings.</summary>
    public string? ScopeKey { get; private set; }

    /// <summary>Gets the serialized JSON payload of the section.</summary>
    public string PayloadJson { get; private set; }

    /// <inheritdoc />
    public DateTimeOffset CreatedAt { get; private set; }

    /// <inheritdoc />
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <inheritdoc />
    public uint Version { get; private set; }

    /// <inheritdoc />
    public IReadOnlyCollection<IDomainEvent> DomainEvents => EmptyEvents;

    /// <summary>Replaces the JSON payload and marks this entry as modified for optimistic concurrency.</summary>
    public void ReplacePayload(string payloadJson)
    {
        PayloadJson = Guard.NotBlank(payloadJson, "Settings payload");
        _touched = true;
    }

    /// <inheritdoc />
    void IAuditable.StampCreated(DateTimeOffset now)
    {
        CreatedAt = now;
        UpdatedAt = now;
    }

    /// <inheritdoc />
    void IAuditable.StampUpdated(DateTimeOffset now) => UpdatedAt = now;

    /// <inheritdoc />
    bool IAggregate.ConsumeTouched()
    {
        var touched = _touched;
        _touched = false;
        return touched;
    }

    /// <inheritdoc />
    void IAggregate.EnsureInvariants()
    {
    }

    /// <inheritdoc />
    void IAggregate.IncrementVersion() => Version++;

    /// <inheritdoc />
    IEnumerable<object> IAggregate.GetDomainEvents() => EmptyEvents;

    /// <inheritdoc />
    IReadOnlyList<IDomainEvent> IAggregate<IDomainEvent>.DequeueDomainEvents() => EmptyEvents;

    private static string? NormalizeScope(string? scopeKey)
    {
        if (string.IsNullOrWhiteSpace(scopeKey)) return null;
        var trimmed = scopeKey.Trim();
        Guard.Against(trimmed.Length > MaxScopeKeyLength, $"Scope key is at most {MaxScopeKeyLength} characters.", "too_long");
        return trimmed;
    }
}
