namespace Majal;

#nullable enable

/// <summary>Runs <see cref="IAggregate.EnsureInvariants"/> on every added, modified, or touched aggregate root before mutation.</summary>
public sealed class AggregateInvariantRule : IMajalSaveRule
{
    /// <inheritdoc />
    public int Order => MajalSaveRuleOrder.Invariants;

    /// <inheritdoc />
    public void Apply(MajalSaveContext context)
    {
        foreach (var entry in context.Entries)
        {
            if (entry.Entity is not IAggregate aggregate) continue;
            if (entry.State is global::Microsoft.EntityFrameworkCore.EntityState.Added
                    or global::Microsoft.EntityFrameworkCore.EntityState.Modified ||
                context.IsTouched(entry.Entity))
            {
                aggregate.EnsureInvariants();
            }
        }
    }
}
