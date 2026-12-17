namespace Majal;

#nullable enable

/// <summary>
/// Applies Majal's persistence rules on save, with the time read once from the injected
/// <see cref="global::System.TimeProvider"/>:
/// <list type="bullet">
/// <item>a row outside a restricted <see cref="IScopedDbContext{TKey}"/> scope is refused (<see cref="ScopeViolationException"/>);</item>
/// <item>a removed <see cref="ISoftDeletable"/> is kept and marked deleted instead, and the children it holds are
/// soft-deleted with it (or kept, when they are not soft-deletable) instead of cascade-deleted;</item>
/// <item>an added <see cref="IAuditable"/> gets both timestamps, and a modified one gets <c>UpdatedAt</c>;</item>
/// <item>an <see cref="IAggregate"/> whose child changed (<c>Touch()</c>) is saved as modified;</item>
/// <item>a modified <see cref="IAggregate"/> gets its <c>Version</c> incremented.</item>
/// </list>
/// </summary>
public sealed class MajalSaveChangesInterceptor : global::Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
{
    private readonly global::System.TimeProvider _timeProvider;

    /// <summary>Creates the interceptor.</summary>
    /// <param name="timeProvider">The clock; <see cref="global::System.TimeProvider.System"/> when <see langword="null"/>.</param>
    public MajalSaveChangesInterceptor(global::System.TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? global::System.TimeProvider.System;
    }

    /// <inheritdoc />
    public override global::Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<global::System.Int32> SavingChanges(
        global::Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
        global::Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<global::System.Int32> result)
    {
        Apply(eventData.Context);
        return result;
    }

    /// <inheritdoc />
    public override global::System.Threading.Tasks.ValueTask<global::Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<global::System.Int32>> SavingChangesAsync(
        global::Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
        global::Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<global::System.Int32> result,
        global::System.Threading.CancellationToken cancellationToken = default)
    {
        Apply(eventData.Context);
        return new global::System.Threading.Tasks.ValueTask<global::Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<global::System.Int32>>(result);
    }

    private void Apply(global::Microsoft.EntityFrameworkCore.DbContext? context)
    {
        if (context is null) return;
        MajalReadOnly.EnsureWritable(context);

        // Changes inside owned and complex (JSON) types are only visible after change detection.
        context.ChangeTracker.DetectChanges();
        var now = _timeProvider.GetUtcNow();

        foreach (var entry in global::System.Linq.Enumerable.ToList(context.ChangeTracker.Entries()))
        {
            MajalScopes.EnsureWritable(context, entry);

            if (entry.State == global::Microsoft.EntityFrameworkCore.EntityState.Deleted && entry.Entity is ISoftDeletable)
                SoftDelete(entry, now);

            var touched = entry.Entity is IAggregate root && root.ConsumeTouched();
            if (entry.State == global::Microsoft.EntityFrameworkCore.EntityState.Added)
            {
                (entry.Entity as IAuditable)?.StampCreated(now);
                continue;
            }

            // A root whose children alone changed is saved too, so that its timestamp and version move.
            if (entry.State != global::Microsoft.EntityFrameworkCore.EntityState.Modified && !(touched && entry.State == global::Microsoft.EntityFrameworkCore.EntityState.Unchanged)) continue;

            if (entry.Entity is IAuditable auditable)
            {
                auditable.StampUpdated(now);
                entry.Property(nameof(IAuditable.UpdatedAt)).IsModified = true;
            }

            if (entry.Entity is IAggregate aggregate)
            {
                aggregate.IncrementVersion();
                entry.Property(nameof(IAggregate.Version)).IsModified = true;
            }
        }
    }

    // Keeps a removed soft-deletable row, and undoes the cascade EF Core applied to the children it still holds:
    // soft-deletable children are soft-deleted with it, the others are kept for a later Restore().
    private static void SoftDelete(global::Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry, global::System.DateTimeOffset now)
    {
        entry.State = global::Microsoft.EntityFrameworkCore.EntityState.Modified;
        ((ISoftDeletable)entry.Entity).Delete(now);

        foreach (var navigation in entry.Navigations)
        {
            if (navigation.Metadata is not global::Microsoft.EntityFrameworkCore.Metadata.INavigation { IsOnDependent: false }) continue;
            var children = navigation.CurrentValue switch
            {
                null => null,
                global::System.Collections.IEnumerable many when navigation.Metadata.IsCollection => many,
                var one => new[] { one },
            };
            if (children is null) continue;

            foreach (var child in children)
            {
                var childEntry = entry.Context.Entry(child);
                if (childEntry.State != global::Microsoft.EntityFrameworkCore.EntityState.Deleted) continue;
                if (child is ISoftDeletable) SoftDelete(childEntry, now);
                else childEntry.State = global::Microsoft.EntityFrameworkCore.EntityState.Unchanged;
            }
        }
    }
}
