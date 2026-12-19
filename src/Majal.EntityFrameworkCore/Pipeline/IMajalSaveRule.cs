namespace Majal;

#nullable enable

/// <summary>A single ordered persistence rule executed by <see cref="MajalSaveChangesInterceptor"/> before saving.</summary>
public interface IMajalSaveRule
{
    /// <summary>Gets the execution order of this rule (lower values run first; see <see cref="MajalSaveRuleOrder"/>).</summary>
    int Order { get; }

    /// <summary>Applies this rule to the current save operation.</summary>
    /// <param name="context">The shared save context containing tracked entries, touched roots, and lazy save clock.</param>
    void Apply(MajalSaveContext context);
}
