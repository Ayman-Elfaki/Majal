namespace Majal;

#nullable enable

/// <summary>Implemented by contexts that expose a clock (e.g. <see cref="MajalDbContext{TLocale}"/>) for <see cref="MajalSaveChangesInterceptor"/>.</summary>
internal interface IMajalClockContext
{
    global::System.TimeProvider Clock { get; }
}

/// <summary>
/// Applies Majal's persistence rules on save, with the time read once from the configured
/// <see cref="global::System.TimeProvider"/> (or the context's clock, or DI, or <see cref="global::System.TimeProvider.System"/>):
/// <list type="bullet">
/// <item>a row outside a restricted <see cref="IScopedDbContext{TKey}"/> scope is refused (<see cref="ScopeViolationException"/>);</item>
/// <item>a removed <see cref="ISoftDeletable"/> is kept and marked deleted instead, and the children it holds are
/// soft-deleted with it (or kept, when they are not soft-deletable) instead of cascade-deleted;</item>
/// <item>an added <see cref="IAuditable"/> gets both timestamps, and a modified one gets <c>UpdatedAt</c>;</item>
/// <item>an added, modified or touched <see cref="IAggregate"/> has its invariants checked
/// (<see cref="IAggregate.EnsureInvariants"/>) before any entry changes;</item>
/// <item>an <see cref="IAggregate"/> whose child changed (<c>Touch()</c>) is saved as modified;</item>
/// <item>a modified <see cref="IAggregate"/> gets its <c>Version</c> incremented.</item>
/// </list>
/// </summary>
public sealed class MajalSaveChangesInterceptor : global::Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
{
    private readonly global::System.TimeProvider? _timeProvider;

    /// <summary>Creates the interceptor.</summary>
    /// <param name="timeProvider">
    /// The clock; when <see langword="null"/>, resolved per save from the context, its DI container, or
    /// <see cref="global::System.TimeProvider.System"/>.
    /// </param>
    public MajalSaveChangesInterceptor(global::System.TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider;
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
        var entries = global::System.Linq.Enumerable.ToList(context.ChangeTracker.Entries());

        // Validate scope rules before mutating any entry so a failure leaves the ChangeTracker untouched.
        foreach (var entry in entries)
            MajalScopes.EnsureWritable(context, entry);

        // Read the touched markers and check the invariants of every root being written before mutating any entry,
        // so a broken rule leaves the ChangeTracker as the command left it.
        var touchedRoots = new global::System.Collections.Generic.HashSet<object>(global::System.Collections.Generic.ReferenceEqualityComparer.Instance);
        foreach (var entry in entries)
        {
            if (entry.Entity is IAggregate root && root.ConsumeTouched())
                touchedRoots.Add(entry.Entity);
        }

        EnsureInvariants(entries, touchedRoots);

        var clock = _timeProvider
            ?? (context is IMajalClockContext clockContext ? clockContext.Clock : null)
            ?? (MajalApplicationServices.Of(context)?.GetService(typeof(global::System.TimeProvider)) as global::System.TimeProvider)
            ?? global::System.TimeProvider.System;
        var now = clock.GetUtcNow();
        var softDeleteVisited = new global::System.Collections.Generic.HashSet<object>(global::System.Collections.Generic.ReferenceEqualityComparer.Instance);
        global::System.Collections.Generic.List<global::Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry>? unidirectionalDeleted = null;

        foreach (var entry in entries)
        {
            if (entry.State == global::Microsoft.EntityFrameworkCore.EntityState.Deleted && entry.Entity is ISoftDeletable)
            {
                unidirectionalDeleted ??= BuildUnidirectionalDeleted(entries);
                SoftDelete(entry, now, softDeleteVisited, unidirectionalDeleted);
            }

            var touched = touchedRoots.Contains(entry.Entity);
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

    private static void EnsureInvariants(
        global::System.Collections.Generic.List<global::Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry> entries,
        global::System.Collections.Generic.HashSet<object> touchedRoots)
    {
        try
        {
            foreach (var entry in entries)
            {
                if (entry.Entity is not IAggregate aggregate) continue;
                if (entry.State is global::Microsoft.EntityFrameworkCore.EntityState.Added or global::Microsoft.EntityFrameworkCore.EntityState.Modified ||
                    touchedRoots.Contains(entry.Entity))
                    aggregate.EnsureInvariants();
            }
        }
        catch
        {
            // The touched markers were read already. Keep what they meant, so that a save after the command fixes the
            // aggregate still writes its root (and moves its version and timestamp).
            foreach (var entry in entries)
            {
                if (entry.State == global::Microsoft.EntityFrameworkCore.EntityState.Unchanged && touchedRoots.Contains(entry.Entity))
                    entry.Property(nameof(IAggregate.Version)).IsModified = true;
            }

            throw;
        }
    }

    private static global::System.Collections.Generic.List<global::Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry> BuildUnidirectionalDeleted(
        global::System.Collections.Generic.List<global::Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry> allEntries)
    {
        var result = new global::System.Collections.Generic.List<global::Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry>();
        foreach (var candidate in allEntries)
        {
            if (candidate.State != global::Microsoft.EntityFrameworkCore.EntityState.Deleted) continue;
            foreach (var fk in candidate.Metadata.GetForeignKeys())
            {
                if (fk.PrincipalToDependent is null)
                {
                    result.Add(candidate);
                    break;
                }
            }
        }

        return result;
    }

    // Keeps a removed soft-deletable row, and undoes the cascade EF Core applied to the children it still holds:
    // soft-deletable children are soft-deleted with it, the others are kept (and their own cascaded descendants too)
    // for a later Restore().
    private static void SoftDelete(
        global::Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry,
        global::System.DateTimeOffset now,
        global::System.Collections.Generic.HashSet<object> visited,
        global::System.Collections.Generic.List<global::Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry> unidirectionalDeleted)
    {
        if (!visited.Add(entry.Entity)) return;

        if (entry.Entity is ISoftDeletable softDeletable)
        {
            entry.State = global::Microsoft.EntityFrameworkCore.EntityState.Modified;
            softDeletable.Delete(now);
        }
        else if (entry.State == global::Microsoft.EntityFrameworkCore.EntityState.Deleted)
        {
            entry.State = global::Microsoft.EntityFrameworkCore.EntityState.Unchanged;
        }

        foreach (var navigation in entry.Navigations)
        {
            if (navigation.Metadata is not global::Microsoft.EntityFrameworkCore.Metadata.INavigation { IsOnDependent: false }) continue;
            var currentValue = navigation.CurrentValue;
            if (currentValue is null) continue;

            if (navigation.Metadata.IsCollection && currentValue is global::System.Collections.IEnumerable many)
            {
                foreach (var child in many)
                {
                    var childEntry = entry.Context.Entry(child);
                    if (childEntry.State != global::Microsoft.EntityFrameworkCore.EntityState.Deleted) continue;
                    SoftDelete(childEntry, now, visited, unidirectionalDeleted);
                }
            }
            else
            {
                var childEntry = entry.Context.Entry(currentValue);
                if (childEntry.State == global::Microsoft.EntityFrameworkCore.EntityState.Deleted)
                    SoftDelete(childEntry, now, visited, unidirectionalDeleted);
            }
        }

        // Handle cascade-deleted dependents connected only by a unidirectional foreign key (no principal navigation).
        foreach (var candidate in unidirectionalDeleted)
        {
            if (candidate.State != global::Microsoft.EntityFrameworkCore.EntityState.Deleted) continue;
            foreach (var fk in candidate.Metadata.GetForeignKeys())
            {
                if (fk.PrincipalToDependent is not null) continue;
                if (!fk.PrincipalEntityType.IsAssignableFrom(entry.Metadata)) continue;
                if (!MatchesPrincipal(entry, candidate, fk)) continue;
                SoftDelete(candidate, now, visited, unidirectionalDeleted);
                break;
            }
        }
    }

    private static bool MatchesPrincipal(
        global::Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry principal,
        global::Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry dependent,
        global::Microsoft.EntityFrameworkCore.Metadata.IForeignKey fk)
    {
        var pkProps = fk.PrincipalKey.Properties;
        var fkProps = fk.Properties;
        if (pkProps.Count != fkProps.Count || pkProps.Count == 0) return false;

        for (var i = 0; i < pkProps.Count; i++)
        {
            var pkValue = principal.Property(pkProps[i].Name).CurrentValue ?? principal.Property(pkProps[i].Name).OriginalValue;
            var fkValue = dependent.Property(fkProps[i].Name).CurrentValue;
            if (pkValue is null || !object.Equals(pkValue, fkValue)) return false;
        }

        return true;
    }
}
