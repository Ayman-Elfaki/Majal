namespace Majal;

#nullable enable

/// <summary>Increments <see cref="IAggregate.Version"/> on modified or touched aggregate roots.</summary>
public sealed class AggregateVersionSaveRule : IMajalSaveRule
{
    /// <inheritdoc />
    public int Order => MajalSaveRuleOrder.Versioning;

    /// <inheritdoc />
    public void Apply(MajalSaveContext context)
    {
        foreach (var entry in context.Entries)
        {
            if (entry.Entity is not IAggregate aggregate) continue;

            if (entry.State != global::Microsoft.EntityFrameworkCore.EntityState.Modified &&
                !(context.IsTouched(entry.Entity) && entry.State == global::Microsoft.EntityFrameworkCore.EntityState.Unchanged))
            {
                continue;
            }

            aggregate.IncrementVersion();
            entry.Property(nameof(IAggregate.Version)).IsModified = true;
        }
    }
}
