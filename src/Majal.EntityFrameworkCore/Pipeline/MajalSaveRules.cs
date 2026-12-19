namespace Majal;

#nullable enable

/// <summary>Provides the default ordered set of built-in <see cref="IMajalSaveRule"/> rules.</summary>
public static class MajalSaveRules
{
    /// <summary>
    /// Gets the default Majal save rules in execution order:
    /// <see cref="ScopeWriteRule"/>, <see cref="AggregateInvariantRule"/>, <see cref="SoftDeleteSaveRule"/>,
    /// <see cref="AuditSaveRule"/>, and <see cref="AggregateVersionSaveRule"/>.
    /// </summary>
    public static global::System.Collections.Generic.IReadOnlyList<IMajalSaveRule> Default { get; } =
    [
        new ScopeWriteRule(),
        new AggregateInvariantRule(),
        new SoftDeleteSaveRule(),
        new AuditSaveRule(),
        new AggregateVersionSaveRule(),
    ];
}
