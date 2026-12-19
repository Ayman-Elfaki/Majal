namespace Majal;

#nullable enable

/// <summary>Implemented by contexts that expose a clock (e.g. <see cref="MajalDbContext{TLocale}"/>) for <see cref="MajalSaveChangesInterceptor"/>.</summary>
internal interface IMajalClockContext
{
    global::System.TimeProvider Clock { get; }
}

/// <summary>
/// Executes an ordered pipeline of <see cref="IMajalSaveRule"/> instances before EF Core saves changes,
/// defaulting to <see cref="MajalSaveRules.Default"/> (scopes, invariants, soft deletes, auditing, and versioning).
/// </summary>
public sealed class MajalSaveChangesInterceptor : global::Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
{
    private readonly global::System.TimeProvider? _timeProvider;
    private readonly IMajalSaveRule[] _rules;

    /// <summary>Creates the interceptor with <see cref="MajalSaveRules.Default"/>.</summary>
    /// <param name="timeProvider">
    /// The clock; when <see langword="null"/>, resolved per save from the context, its DI container, or
    /// <see cref="global::System.TimeProvider.System"/>.
    /// </param>
    public MajalSaveChangesInterceptor(global::System.TimeProvider? timeProvider = null)
        : this(timeProvider, null)
    {
    }

    /// <summary>Creates the interceptor with a custom ordered set of <see cref="IMajalSaveRule"/> instances.</summary>
    /// <param name="timeProvider">
    /// The clock; when <see langword="null"/>, resolved per save from the context, its DI container, or
    /// <see cref="global::System.TimeProvider.System"/>.
    /// </param>
    /// <param name="rules">The rules to execute; <see cref="MajalSaveRules.Default"/> when <see langword="null"/>.</param>
    public MajalSaveChangesInterceptor(
        global::System.TimeProvider? timeProvider,
        global::System.Collections.Generic.IEnumerable<IMajalSaveRule>? rules)
    {
        _timeProvider = timeProvider;
        _rules = global::System.Linq.Enumerable.ToArray(
            global::System.Linq.Enumerable.OrderBy(rules ?? MajalSaveRules.Default, static r => r.Order));
    }

    /// <summary>Gets the ordered rules executed by this interceptor.</summary>
    public global::System.Collections.Generic.IReadOnlyList<IMajalSaveRule> Rules => _rules;

    /// <inheritdoc />
    public override global::Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> SavingChanges(
        global::Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
        global::Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result)
    {
        Apply(eventData.Context);
        return result;
    }

    /// <inheritdoc />
    public override global::System.Threading.Tasks.ValueTask<global::Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
        global::Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
        global::Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
        global::System.Threading.CancellationToken cancellationToken = default)
    {
        Apply(eventData.Context);
        return new global::System.Threading.Tasks.ValueTask<global::Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>>(result);
    }

    private void Apply(global::Microsoft.EntityFrameworkCore.DbContext? context)
    {
        if (context is null) return;
        MajalReadOnly.EnsureWritable(context);

        // Changes inside owned and complex (JSON) types are only visible after change detection.
        context.ChangeTracker.DetectChanges();
        var entries = global::System.Linq.Enumerable.ToList(context.ChangeTracker.Entries());

        var touchedRoots = new global::System.Collections.Generic.HashSet<object>(global::System.Collections.Generic.ReferenceEqualityComparer.Instance);
        foreach (var entry in entries)
        {
            if (entry.Entity is IAggregate root && root.ConsumeTouched())
                touchedRoots.Add(entry.Entity);
        }

        var saveContext = new MajalSaveContext(
            context,
            entries,
            touchedRoots,
            () =>
            {
                var clock = _timeProvider
                    ?? (context is IMajalClockContext clockContext ? clockContext.Clock : null)
                    ?? (MajalApplicationServices.Of(context)?.GetService(typeof(global::System.TimeProvider)) as global::System.TimeProvider)
                    ?? global::System.TimeProvider.System;
                return clock.GetUtcNow();
            });

        try
        {
            foreach (var rule in _rules)
                rule.Apply(saveContext);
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
}
