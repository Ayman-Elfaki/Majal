namespace Majal;

#nullable enable

/// <summary>Stamps <see cref="IAuditable.CreatedAt"/> and <see cref="IAuditable.UpdatedAt"/> using the save's single UTC timestamp.</summary>
public sealed class AuditSaveRule : IMajalSaveRule
{
    /// <inheritdoc />
    public int Order => MajalSaveRuleOrder.Auditing;

    /// <inheritdoc />
    public void Apply(MajalSaveContext context)
    {
        foreach (var entry in context.Entries)
        {
            if (entry.Entity is not IAuditable auditable) continue;

            if (entry.State == global::Microsoft.EntityFrameworkCore.EntityState.Added)
            {
                auditable.StampCreated(context.UtcNow);
                continue;
            }

            if (entry.State != global::Microsoft.EntityFrameworkCore.EntityState.Modified &&
                !(context.IsTouched(entry.Entity) && entry.State == global::Microsoft.EntityFrameworkCore.EntityState.Unchanged))
            {
                continue;
            }

            auditable.StampUpdated(context.UtcNow);
            entry.Property(nameof(IAuditable.UpdatedAt)).IsModified = true;
        }
    }
}
