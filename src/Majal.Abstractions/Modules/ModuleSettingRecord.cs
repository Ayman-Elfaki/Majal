using System;
using System.Collections.Generic;

namespace Majal;

/// <summary>
/// Per-module persisted settings row storing a single typed section payload globally (<c>ScopeKey == null</c>)
/// or as a scope override (<c>ScopeKey != null</c>), with auditing and optimistic concurrency tracking.
/// </summary>
/// <typeparam name="TScopeKey">The scope identifier type (for example, <see cref="Guid"/> nullable or <see cref="string"/>).</typeparam>
public abstract class ModuleSettingRecord<TScopeKey> : IEntity<Guid>, IAggregate<IDomainEvent>, IAuditable
{
    /// <summary>Maximum allowed length of <see cref="SectionKey"/>.</summary>
    public const int MaxSectionKeyLength = 80;

    private static readonly IReadOnlyList<IDomainEvent> EmptyEvents = Array.Empty<IDomainEvent>();
    private bool _touched;

    /// <summary>Initializes a new instance for materialization by EF Core.</summary>
    protected ModuleSettingRecord()
    {
        SectionKey = null!;
        PayloadJson = null!;
    }

    /// <summary>Initializes a new settings row for <paramref name="sectionKey"/> and optional <paramref name="scopeKey"/>.</summary>
    protected ModuleSettingRecord(string sectionKey, TScopeKey? scopeKey, string payloadJson)
    {
        Id = NewId();
        SectionKey = Guard.MaxLength(sectionKey, MaxSectionKeyLength, "Section key").ToLowerInvariant();
        ScopeKey = scopeKey;
        PayloadJson = Guard.NotBlank(payloadJson, "Settings payload");
    }

    /// <inheritdoc />
    public Guid Id { get; protected init; }

    /// <summary>Gets the normalized lowercase key of the settings section.</summary>
    public string SectionKey { get; private set; }

    /// <summary>Gets the optional scope key for a scope override, or <see langword="null"/>/<see langword="default"/> for global settings.</summary>
    public TScopeKey? ScopeKey { get; private set; }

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

    /// <summary>Replaces the JSON payload and marks this aggregate as modified for optimistic concurrency.</summary>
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

    private static Guid NewId() =>
#if NET11_0_OR_GREATER
        Guid.CreateVersion7();
#else
        Guid.NewGuid();
#endif
}

/// <summary>
/// Convenience base class for module settings rows with global-only or <see cref="string"/>-scoped overrides.
/// </summary>
public abstract class ModuleSettingRecord : ModuleSettingRecord<string>
{
    /// <summary>Initializes a new instance for materialization by EF Core.</summary>
    protected ModuleSettingRecord()
    {
    }

    /// <summary>Initializes a new settings row for <paramref name="sectionKey"/> and optional <paramref name="scopeKey"/>.</summary>
    protected ModuleSettingRecord(string sectionKey, string? scopeKey, string payloadJson)
        : base(sectionKey, scopeKey, payloadJson)
    {
    }
}
