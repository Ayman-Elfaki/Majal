namespace Majal;

#nullable enable

/// <summary>
/// Intercepts deletion of <see cref="ISoftDeletable"/> entries, keeping them as modified rows with <c>DeletedAt</c>
/// stamped and undoing EF Core cascade deletes on their children (soft-deleting soft-deletable children and keeping others).
/// </summary>
public sealed class SoftDeleteSaveRule : IMajalSaveRule
{
    /// <inheritdoc />
    public int Order => MajalSaveRuleOrder.SoftDelete;

    /// <inheritdoc />
    public void Apply(MajalSaveContext context)
    {
        global::System.Collections.Generic.HashSet<object>? visited = null;
        global::System.Collections.Generic.List<global::Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry>? unidirectionalDeleted = null;

        foreach (var entry in context.Entries)
        {
            if (entry.State != global::Microsoft.EntityFrameworkCore.EntityState.Deleted || entry.Entity is not ISoftDeletable)
                continue;

            visited ??= new global::System.Collections.Generic.HashSet<object>(global::System.Collections.Generic.ReferenceEqualityComparer.Instance);
            unidirectionalDeleted ??= BuildUnidirectionalDeleted(context.Entries);
            SoftDelete(entry, context.UtcNow, visited, unidirectionalDeleted);
        }
    }

    private static global::System.Collections.Generic.List<global::Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry> BuildUnidirectionalDeleted(
        global::System.Collections.Generic.IReadOnlyList<global::Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry> allEntries)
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
