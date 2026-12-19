namespace Majal;

#nullable enable

/// <summary>Validates that every tracked entry being written falls inside an active <see cref="IScopedDbContext{TKey}"/> scope.</summary>
public sealed class ScopeWriteRule : IMajalSaveRule
{
    /// <inheritdoc />
    public int Order => MajalSaveRuleOrder.Scopes;

    /// <inheritdoc />
    public void Apply(MajalSaveContext context)
    {
        foreach (var entry in context.Entries)
            MajalScopes.EnsureWritable(context.DbContext, entry);
    }
}
