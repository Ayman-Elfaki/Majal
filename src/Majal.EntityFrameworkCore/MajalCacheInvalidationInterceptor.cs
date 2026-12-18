namespace Majal;

#nullable enable

/// <summary>
/// Invalidates the cache tags of added, modified and deleted <see cref="CachedAttribute"/> entities once the
/// changes are durably committed: right after the save, or when the explicit transaction around it commits. A
/// failed save or a rollback invalidates nothing, and a failing invalidator is logged rather than failing the
/// already committed save, so give cached entries an expiry as a backstop.
/// </summary>
/// <remarks>
/// The <see cref="ICacheInvalidator"/> is the one given to the constructor or, when there is none, the one
/// registered in the application service provider that created the context. Without either it does nothing.
/// Bulk <c>ExecuteUpdate</c> and <c>ExecuteDelete</c> calls bypass it.
/// </remarks>
public sealed class MajalCacheInvalidationInterceptor
    : global::Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor,
      global::Microsoft.EntityFrameworkCore.Diagnostics.IDbTransactionInterceptor
{
    private static readonly global::System.Collections.Concurrent.ConcurrentDictionary<global::System.Type, string[]> TagsByType = new();
    private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<global::Microsoft.EntityFrameworkCore.DbContext, State> States = new();

    private readonly ICacheInvalidator? _invalidator;

    /// <summary>Creates the interceptor.</summary>
    /// <param name="invalidator">The invalidator; resolved from the context's application services when <see langword="null"/>.</param>
    public MajalCacheInvalidationInterceptor(ICacheInvalidator? invalidator = null) => _invalidator = invalidator;

    /// <summary>Gets the cache tags of an entity type: those of its <see cref="CachedAttribute"/>, or none when it is not cached.</summary>
    public static global::System.Collections.Generic.IReadOnlyList<string> TagsOf(global::System.Type entityType) =>
        TagsByType.GetOrAdd(entityType, static type =>
        {
            var cached = (CachedAttribute?)global::System.Attribute.GetCustomAttribute(type, typeof(CachedAttribute), inherit: true);
            if (cached is null) return [];
            return cached.Tags.Length > 0 ? cached.Tags : [type.Name];
        });

    /// <inheritdoc />
    public override global::Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> SavingChanges(
        global::Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
        global::Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result)
    {
        Track(eventData.Context);
        return result;
    }

    /// <inheritdoc />
    public override global::System.Threading.Tasks.ValueTask<global::Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
        global::Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
        global::Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
        global::System.Threading.CancellationToken cancellationToken = default)
    {
        Track(eventData.Context);
        return new(result);
    }

    /// <inheritdoc />
    public override int SavedChanges(global::Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesCompletedEventData eventData, int result)
    {
        InvalidateAsync(eventData.Context, Saved(eventData.Context), global::System.Threading.CancellationToken.None).GetAwaiter().GetResult();
        return result;
    }

    /// <inheritdoc />
    public override async global::System.Threading.Tasks.ValueTask<int> SavedChangesAsync(
        global::Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesCompletedEventData eventData,
        int result,
        global::System.Threading.CancellationToken cancellationToken = default)
    {
        await InvalidateAsync(eventData.Context, Saved(eventData.Context), cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <inheritdoc />
    public override void SaveChangesFailed(global::Microsoft.EntityFrameworkCore.Diagnostics.DbContextErrorEventData eventData) =>
        ClearChanged(eventData.Context);

    /// <inheritdoc />
    public override global::System.Threading.Tasks.Task SaveChangesFailedAsync(
        global::Microsoft.EntityFrameworkCore.Diagnostics.DbContextErrorEventData eventData,
        global::System.Threading.CancellationToken cancellationToken = default)
    {
        ClearChanged(eventData.Context);
        return global::System.Threading.Tasks.Task.CompletedTask;
    }

    /// <inheritdoc />
    public void TransactionCommitted(global::System.Data.Common.DbTransaction transaction, global::Microsoft.EntityFrameworkCore.Diagnostics.TransactionEndEventData eventData) =>
        InvalidateAsync(eventData.Context, TakePending(eventData.Context, transaction), global::System.Threading.CancellationToken.None).GetAwaiter().GetResult();

    /// <inheritdoc />
    public global::System.Threading.Tasks.Task TransactionCommittedAsync(
        global::System.Data.Common.DbTransaction transaction,
        global::Microsoft.EntityFrameworkCore.Diagnostics.TransactionEndEventData eventData,
        global::System.Threading.CancellationToken cancellationToken = default) =>
        InvalidateAsync(eventData.Context, TakePending(eventData.Context, transaction), cancellationToken);

    /// <inheritdoc />
    public void TransactionRolledBack(global::System.Data.Common.DbTransaction transaction, global::Microsoft.EntityFrameworkCore.Diagnostics.TransactionEndEventData eventData) =>
        Clear(eventData.Context);

    /// <inheritdoc />
    public global::System.Threading.Tasks.Task TransactionRolledBackAsync(
        global::System.Data.Common.DbTransaction transaction,
        global::Microsoft.EntityFrameworkCore.Diagnostics.TransactionEndEventData eventData,
        global::System.Threading.CancellationToken cancellationToken = default)
    {
        Clear(eventData.Context);
        return global::System.Threading.Tasks.Task.CompletedTask;
    }

    /// <inheritdoc />
    public void TransactionFailed(global::System.Data.Common.DbTransaction transaction, global::Microsoft.EntityFrameworkCore.Diagnostics.TransactionErrorEventData eventData) =>
        Clear(eventData.Context);

    /// <inheritdoc />
    public global::System.Threading.Tasks.Task TransactionFailedAsync(
        global::System.Data.Common.DbTransaction transaction,
        global::Microsoft.EntityFrameworkCore.Diagnostics.TransactionErrorEventData eventData,
        global::System.Threading.CancellationToken cancellationToken = default)
    {
        Clear(eventData.Context);
        return global::System.Threading.Tasks.Task.CompletedTask;
    }

    private static void Track(global::Microsoft.EntityFrameworkCore.DbContext? context)
    {
        if (context is null) return;

        var state = EnsureCurrent(context, create: false);
        global::System.Collections.Generic.HashSet<string>? changed = null;
        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (global::Microsoft.EntityFrameworkCore.EntityState.Added
                or global::Microsoft.EntityFrameworkCore.EntityState.Modified
                or global::Microsoft.EntityFrameworkCore.EntityState.Deleted)) continue;

            var tags = TagsOf(entry.Metadata.ClrType);
            if (tags.Count == 0) continue;

            state ??= EnsureCurrent(context, create: true)!;
            changed ??= state.Changed;
            changed.UnionWith(tags);
        }
    }

    private static string[] Saved(global::Microsoft.EntityFrameworkCore.DbContext? context)
    {
        if (context is null) return [];
        var state = EnsureCurrent(context, create: false);
        if (state is null || state.Changed.Count == 0) return [];

        if (ActiveTransaction(context) is { } currentTx)
        {
            state.Transaction = new global::System.WeakReference<global::System.Data.Common.DbTransaction>(currentTx);
            state.Pending.UnionWith(state.Changed);
            state.Changed.Clear();
            return [];
        }

        var tags = global::System.Linq.Enumerable.ToArray(state.Changed);
        state.Changed.Clear();
        return tags;
    }

    private static string[] TakePending(
        global::Microsoft.EntityFrameworkCore.DbContext? context,
        global::System.Data.Common.DbTransaction transaction)
    {
        if (context is null || !States.TryGetValue(context, out var state)) return [];
        if (state.Lease != context.ContextId.Lease ||
            state.Pending.Count == 0 ||
            (state.Transaction is not null && !Matches(state.Transaction, transaction)))
        {
            state.Changed.Clear();
            state.Pending.Clear();
            state.Transaction = null;
            return [];
        }

        var tags = global::System.Linq.Enumerable.ToArray(state.Pending);
        state.Pending.Clear();
        state.Transaction = null;
        return tags;
    }

    private static void ClearChanged(global::Microsoft.EntityFrameworkCore.DbContext? context)
    {
        if (context is null || !States.TryGetValue(context, out var state)) return;
        state.Changed.Clear();
    }

    private static void Clear(global::Microsoft.EntityFrameworkCore.DbContext? context)
    {
        if (context is null || !States.TryGetValue(context, out var state)) return;
        state.Changed.Clear();
        state.Pending.Clear();
        state.Transaction = null;
    }

    private static State? EnsureCurrent(global::Microsoft.EntityFrameworkCore.DbContext context, bool create)
    {
        if (!States.TryGetValue(context, out var state))
        {
            if (!create) return null;
            state = States.GetValue(context, static _ => new State());
        }

        var currentTx = ActiveTransaction(context);
        if (state.Lease != context.ContextId.Lease ||
            (state.Transaction is not null && !Matches(state.Transaction, currentTx)))
        {
            state.Changed.Clear();
            state.Pending.Clear();
            state.Transaction = null;
            state.Lease = context.ContextId.Lease;
        }

        return state;
    }

    private static global::System.Data.Common.DbTransaction? ActiveTransaction(global::Microsoft.EntityFrameworkCore.DbContext context)
    {
        var current = context.Database.CurrentTransaction;
        return current is null
            ? null
            : global::Microsoft.EntityFrameworkCore.Storage.DbContextTransactionExtensions.GetDbTransaction(current);
    }

    private static bool Matches(
        global::System.WeakReference<global::System.Data.Common.DbTransaction> reference,
        global::System.Data.Common.DbTransaction? current) =>
        current is not null && reference.TryGetTarget(out var target) && ReferenceEquals(target, current);

    private global::System.Threading.Tasks.Task InvalidateAsync(
        global::Microsoft.EntityFrameworkCore.DbContext? context,
        string[] tags,
        global::System.Threading.CancellationToken cancellationToken)
    {
        if (tags.Length == 0 || context is null) return global::System.Threading.Tasks.Task.CompletedTask;

        var invalidator = _invalidator ?? (ICacheInvalidator?)MajalApplicationServices.Of(context)?.GetService(typeof(ICacheInvalidator));
        return invalidator is null ? global::System.Threading.Tasks.Task.CompletedTask : InvalidateSafelyAsync(context, invalidator, tags, cancellationToken);
    }

    // The changes are already committed here, so a cache failure must not surface as a failed save (a caller would
    // retry and write twice). It is logged instead, and the entries expire on their own.
    private static async global::System.Threading.Tasks.Task InvalidateSafelyAsync(
        global::Microsoft.EntityFrameworkCore.DbContext context,
        ICacheInvalidator invalidator,
        string[] tags,
        global::System.Threading.CancellationToken cancellationToken)
    {
        try
        {
            await invalidator.InvalidateAsync(tags, cancellationToken).ConfigureAwait(false);
        }
        catch (global::System.Exception exception)
        {
            var loggers = (global::Microsoft.Extensions.Logging.ILoggerFactory?)
                ((global::Microsoft.EntityFrameworkCore.Infrastructure.IInfrastructure<global::System.IServiceProvider>)context)
                .Instance.GetService(typeof(global::Microsoft.Extensions.Logging.ILoggerFactory));
            if (loggers is null) return;
            var logger = global::Microsoft.Extensions.Logging.LoggerFactoryExtensions.CreateLogger<MajalCacheInvalidationInterceptor>(loggers);
            global::Microsoft.Extensions.Logging.LoggerExtensions.LogError(logger, exception,
                "Invalidating the cache tags {Tags} failed after the changes were committed; cached entries stay stale until they expire.",
                string.Join(", ", tags));
        }
    }

    private sealed class State
    {
        public int Lease { get; set; }
        public global::System.WeakReference<global::System.Data.Common.DbTransaction>? Transaction { get; set; }
        public global::System.Collections.Generic.HashSet<string> Changed { get; } = new(global::System.StringComparer.Ordinal);
        public global::System.Collections.Generic.HashSet<string> Pending { get; } = new(global::System.StringComparer.Ordinal);
    }
}

/// <summary>
/// A context that carries the service provider of the current scope, for the cases where EF Core's own application
/// service provider is the wrong one: pooled contexts (whose provider is the root) and contexts created with
/// <see langword="new"/> (which have none). <c>MajalDbContext</c> implements it.
/// </summary>
public interface IMajalServicesContext
{
    /// <summary>Gets the provider Majal resolves reactions and the cache invalidator from, when set.</summary>
    global::System.IServiceProvider? Services { get; }
}

/// <summary>Finds the service provider Majal resolves application services from for a context.</summary>
public static class MajalApplicationServices
{
    /// <summary>
    /// Gets the context's <see cref="IMajalServicesContext.Services"/> when set, else the application service
    /// provider <c>AddDbContext</c> (or <c>UseApplicationServiceProvider</c>) gave <paramref name="context"/>, else
    /// <see langword="null"/>.
    /// </summary>
    public static global::System.IServiceProvider? Of(global::Microsoft.EntityFrameworkCore.DbContext context)
    {
        if (context is IMajalServicesContext { Services: { } services }) return services;

        var options = (global::Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptions?)
            ((global::Microsoft.EntityFrameworkCore.Infrastructure.IInfrastructure<global::System.IServiceProvider>)context)
            .Instance.GetService(typeof(global::Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptions));
        return options?.FindExtension<global::Microsoft.EntityFrameworkCore.Infrastructure.CoreOptionsExtension>()?.ApplicationServiceProvider;
    }
}
