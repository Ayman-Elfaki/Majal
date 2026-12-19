namespace Majal;

#nullable enable

/// <summary>Default execution order values for built-in and custom <see cref="IMajalSaveRule"/> instances.</summary>
public static class MajalSaveRuleOrder
{
    /// <summary>Validates <see cref="IScopedDbContext{TKey}"/> write boundaries before any entry is mutated.</summary>
    public const int Scopes = 100;

    /// <summary>Checks <see cref="IAggregate.EnsureInvariants"/> on added, modified, or touched aggregate roots.</summary>
    public const int Invariants = 200;

    /// <summary>Converts deleted <see cref="ISoftDeletable"/> entries to soft-deleted updates and undoes cascades.</summary>
    public const int SoftDelete = 300;

    /// <summary>Stamps <see cref="IAuditable"/> creation and update timestamps.</summary>
    public const int Auditing = 400;

    /// <summary>Increments <see cref="IAggregate.Version"/> on modified or touched aggregate roots.</summary>
    public const int Versioning = 500;

    /// <summary>Default starting order for user-registered custom save rules.</summary>
    public const int Custom = 1000;
}
