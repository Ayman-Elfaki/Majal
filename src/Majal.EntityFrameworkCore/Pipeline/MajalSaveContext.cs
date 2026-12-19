namespace Majal;

#nullable enable

/// <summary>Shared state passed to every <see cref="IMajalSaveRule"/> during a single save operation.</summary>
public sealed class MajalSaveContext
{
    private readonly global::System.Func<global::System.DateTimeOffset> _utcNowFactory;
    private global::System.DateTimeOffset? _utcNow;

    /// <summary>Initializes a new <see cref="MajalSaveContext"/>.</summary>
    public MajalSaveContext(
        global::Microsoft.EntityFrameworkCore.DbContext dbContext,
        global::System.Collections.Generic.IReadOnlyList<global::Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry> entries,
        global::System.Collections.Generic.IReadOnlySet<object> touchedRoots,
        global::System.Func<global::System.DateTimeOffset> utcNowFactory)
    {
        DbContext = dbContext ?? throw new global::System.ArgumentNullException(nameof(dbContext));
        Entries = entries ?? throw new global::System.ArgumentNullException(nameof(entries));
        TouchedRoots = touchedRoots ?? throw new global::System.ArgumentNullException(nameof(touchedRoots));
        _utcNowFactory = utcNowFactory ?? throw new global::System.ArgumentNullException(nameof(utcNowFactory));
    }

    /// <summary>Gets the saving EF Core context.</summary>
    public global::Microsoft.EntityFrameworkCore.DbContext DbContext { get; }

    /// <summary>Gets the snapshot of tracked entries captured before rules run.</summary>
    public global::System.Collections.Generic.IReadOnlyList<global::Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry> Entries { get; }

    /// <summary>Gets the aggregate roots whose <c>Touch()</c> marker was consumed for this save.</summary>
    public global::System.Collections.Generic.IReadOnlySet<object> TouchedRoots { get; }

    /// <summary>
    /// Gets the single UTC timestamp for this save, resolved lazily from the configured <see cref="global::System.TimeProvider"/>
    /// the first time a rule reads it so every rule in the save shares the same timestamp.
    /// </summary>
    public global::System.DateTimeOffset UtcNow => _utcNow ??= _utcNowFactory();

    /// <summary>Returns whether <paramref name="entity"/> had its <c>Touch()</c> marker set for this save.</summary>
    public bool IsTouched(object entity) => TouchedRoots.Contains(entity);
}
