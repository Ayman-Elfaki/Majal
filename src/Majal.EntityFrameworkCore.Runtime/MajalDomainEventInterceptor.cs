namespace Majal;

#nullable enable

/// <summary>
/// Runs the <see cref="IDomainEventReaction{TEvent}"/> and <see cref="IDomainEventReaction{TEvent, TContext}"/>
/// services registered for the domain events of the tracked aggregates before a save, so that their changes are
/// written in the same save and a failing reaction aborts it. The second form is handed the saving context.
/// </summary>
/// <remarks>
/// Each reaction handles an event once: when one fails, the next save runs it again but not the reactions that
/// already succeeded. Events stay on their aggregate for publishing after the commit. A reaction must not call
/// <c>SaveChanges</c> itself. Reactions are resolved from the provider given to the constructor, else from the
/// context's <see cref="IMajalServicesContext.Services"/>, else from the application service provider that
/// created the context (set by <c>AddDbContext</c>). Both class and <c>record struct</c> events are supported.
/// </remarks>
public sealed class MajalDomainEventInterceptor : global::Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
{
    /// <summary>How many rounds of reactions raising further events one save allows.</summary>
    public const int MaxReactionPasses = 8;

    // Per aggregate, the events seen and their reaction progress; an event is done once all of its reactions
    // completed, so a reaction that failed runs again on the next save while the ones that succeeded do not.
    private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<object, AggregateProgress> ProgressByAggregate = new();
    private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<global::Microsoft.EntityFrameworkCore.DbContext, object> Reacting = new();
    private static readonly global::System.Collections.Concurrent.ConcurrentDictionary<global::System.Type, global::System.Func<object, global::System.Collections.IEnumerable>?> EventReaders = new();
    private static readonly global::System.Collections.Concurrent.ConcurrentDictionary<(global::System.Type Event, global::System.Type Context), global::System.Func<global::System.IServiceProvider, global::Microsoft.EntityFrameworkCore.DbContext, object, EventProgress, global::System.Threading.CancellationToken, global::System.Threading.Tasks.Task>> Invokers = new();
    private static readonly object Marker = new();

    private readonly global::System.IServiceProvider? _services;

    /// <summary>Creates the interceptor.</summary>
    /// <param name="services">
    /// Where to resolve reactions from; when <see langword="null"/>, the context's <see cref="IMajalServicesContext.Services"/>
    /// or else its application service provider.
    /// </param>
    public MajalDomainEventInterceptor(global::System.IServiceProvider? services = null) => _services = services;

    /// <inheritdoc />
    public override global::Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> SavingChanges(
        global::Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
        global::Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result)
    {
        ReactAsync(eventData.Context, global::System.Threading.CancellationToken.None).GetAwaiter().GetResult();
        return result;
    }

    /// <inheritdoc />
    public override async global::System.Threading.Tasks.ValueTask<global::Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
        global::Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
        global::Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
        global::System.Threading.CancellationToken cancellationToken = default)
    {
        await ReactAsync(eventData.Context, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private async global::System.Threading.Tasks.Task ReactAsync(
        global::Microsoft.EntityFrameworkCore.DbContext? context,
        global::System.Threading.CancellationToken cancellationToken)
    {
        if (context is null) return;
        MajalReadOnly.EnsureWritable(context);

        if (Reacting.TryGetValue(context, out _))
            throw new global::System.InvalidOperationException(
                "SaveChanges was called from inside a domain event reaction. A reaction's changes are saved together with " +
                "the command that raised the event, so the reaction must not save them itself.");

        var services = _services ?? MajalApplicationServices.Of(context);
        if (services is null)
        {
            if (PendingEvents(context).Count > 0) WarnNoServices(context);
            return;
        }

        Reacting.AddOrUpdate(context, Marker);
        try
        {
            for (var pass = 0; ; pass++)
            {
                var pending = PendingEvents(context);
                if (pending.Count == 0) return;

                if (pass == MaxReactionPasses)
                    throw new global::System.InvalidOperationException(
                        $"Domain event reactions kept raising events after {MaxReactionPasses} rounds; check for a reaction cycle.");

                foreach (var (domainEvent, progress) in pending)
                {
                    await Invokers.GetOrAdd((domainEvent.GetType(), context.GetType()), CreateInvoker)(services, context, domainEvent, progress, cancellationToken)
                        .ConfigureAwait(false);
                    progress.Done = true;
                }
            }
        }
        finally
        {
            Reacting.Remove(context);
        }
    }

    private static void WarnNoServices(global::Microsoft.EntityFrameworkCore.DbContext context)
    {
        var loggers = (global::Microsoft.Extensions.Logging.ILoggerFactory?)
            ((global::Microsoft.EntityFrameworkCore.Infrastructure.IInfrastructure<global::System.IServiceProvider>)context)
            .Instance.GetService(typeof(global::Microsoft.Extensions.Logging.ILoggerFactory));
        var logger = loggers is null ? null : global::Microsoft.Extensions.Logging.LoggerFactoryExtensions.CreateLogger<MajalDomainEventInterceptor>(loggers);
        if (logger is null) return;
        global::Microsoft.Extensions.Logging.LoggerExtensions.LogWarning(logger,
            "{Context} has domain events but no service provider, so no IDomainEventReaction ran. Create the context " +
            "through dependency injection, or set its Services.", context.GetType().Name);
    }

    private static global::System.Collections.Generic.List<(object Event, EventProgress Progress)> PendingEvents(global::Microsoft.EntityFrameworkCore.DbContext context)
    {
        var pending = new global::System.Collections.Generic.List<(object Event, EventProgress Progress)>();
        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.Entity is not IAggregate) continue;
            var events = EventReaders.GetOrAdd(entry.Entity.GetType(), CreateEventReader)?.Invoke(entry.Entity);
            if (events is null) continue;

            var aggregateProgress = ProgressByAggregate.GetValue(entry.Entity, static _ => new AggregateProgress());
            var index = 0;
            foreach (var domainEvent in events)
            {
                if (domainEvent is null) continue;
                var slot = aggregateProgress.GetOrResetSlot(index, domainEvent);
                if (!slot.Done) pending.Add((domainEvent, slot));
                index++;
            }

            aggregateProgress.TrimTo(index);
        }

        return pending;
    }

    private static global::System.Func<object, global::System.Collections.IEnumerable>? CreateEventReader(global::System.Type aggregateType)
    {
        foreach (var contract in aggregateType.GetInterfaces())
        {
            if (!contract.IsGenericType || contract.GetGenericTypeDefinition() != typeof(IAggregate<>)) continue;
            var property = contract.GetProperty("DomainEvents")!;
            return aggregate => (global::System.Collections.IEnumerable)property.GetValue(aggregate)!;
        }

        return null;
    }

    // Runs the event's reactions: first IDomainEventReaction<TEvent>, then IDomainEventReaction<TEvent, TContext> for the
    // saving context's type and each of its base types.
    private static global::System.Func<global::System.IServiceProvider, global::Microsoft.EntityFrameworkCore.DbContext, object, EventProgress, global::System.Threading.CancellationToken, global::System.Threading.Tasks.Task> CreateInvoker((global::System.Type Event, global::System.Type Context) key)
    {
        var steps = new global::System.Collections.Generic.List<global::System.Func<global::System.IServiceProvider, global::Microsoft.EntityFrameworkCore.DbContext, object, EventProgress, global::System.Threading.CancellationToken, global::System.Threading.Tasks.Task>>
        {
            Step(nameof(ReactAllAsync), key.Event),
        };
        for (var type = key.Context; type is not null && typeof(global::Microsoft.EntityFrameworkCore.DbContext).IsAssignableFrom(type); type = type.BaseType)
            if (!type.ContainsGenericParameters) steps.Add(Step(nameof(ReactWithContextAsync), key.Event, type));

        return async (services, context, domainEvent, progress, cancellationToken) =>
        {
            foreach (var step in steps)
                await step(services, context, domainEvent, progress, cancellationToken).ConfigureAwait(false);
        };
    }

    private static global::System.Func<global::System.IServiceProvider, global::Microsoft.EntityFrameworkCore.DbContext, object, EventProgress, global::System.Threading.CancellationToken, global::System.Threading.Tasks.Task> Step(string method, params global::System.Type[] typeArguments) =>
        (global::System.Func<global::System.IServiceProvider, global::Microsoft.EntityFrameworkCore.DbContext, object, EventProgress, global::System.Threading.CancellationToken, global::System.Threading.Tasks.Task>)global::System.Delegate.CreateDelegate(
            typeof(global::System.Func<global::System.IServiceProvider, global::Microsoft.EntityFrameworkCore.DbContext, object, EventProgress, global::System.Threading.CancellationToken, global::System.Threading.Tasks.Task>),
            typeof(MajalDomainEventInterceptor)
                .GetMethod(method, global::System.Reflection.BindingFlags.NonPublic | global::System.Reflection.BindingFlags.Static)!
                .MakeGenericMethod(typeArguments));

    private static async global::System.Threading.Tasks.Task ReactAllAsync<TEvent>(
        global::System.IServiceProvider services,
        global::Microsoft.EntityFrameworkCore.DbContext context,
        object domainEvent,
        EventProgress progress,
        global::System.Threading.CancellationToken cancellationToken)
    {
        var reactions = (global::System.Collections.Generic.IEnumerable<IDomainEventReaction<TEvent>>?)
            services.GetService(typeof(global::System.Collections.Generic.IEnumerable<IDomainEventReaction<TEvent>>));
        if (reactions is null) return;

        foreach (var reaction in reactions)
        {
            var key = (reaction.GetType(), typeof(IDomainEventReaction<TEvent>));
            if (progress.Completed.Contains(key)) continue;
            await reaction.ReactAsync((TEvent)domainEvent, cancellationToken).ConfigureAwait(false);
            progress.Completed.Add(key);
        }
    }

    private static async global::System.Threading.Tasks.Task ReactWithContextAsync<TEvent, TContext>(
        global::System.IServiceProvider services,
        global::Microsoft.EntityFrameworkCore.DbContext context,
        object domainEvent,
        EventProgress progress,
        global::System.Threading.CancellationToken cancellationToken)
    {
        var reactions = (global::System.Collections.Generic.IEnumerable<IDomainEventReaction<TEvent, TContext>>?)
            services.GetService(typeof(global::System.Collections.Generic.IEnumerable<IDomainEventReaction<TEvent, TContext>>));
        if (reactions is null) return;

        foreach (var reaction in reactions)
        {
            var key = (reaction.GetType(), typeof(IDomainEventReaction<TEvent, TContext>));
            if (progress.Completed.Contains(key)) continue;
            await reaction.ReactAsync((TEvent)domainEvent, (TContext)(object)context, cancellationToken).ConfigureAwait(false);
            progress.Completed.Add(key);
        }
    }

    private sealed class AggregateProgress
    {
        private readonly global::System.Collections.Generic.List<(object Event, EventProgress Progress)> _slots = new();

        public EventProgress GetOrResetSlot(int index, object domainEvent)
        {
            if (index < _slots.Count)
            {
                var (existingEvent, progress) = _slots[index];
                var same = domainEvent.GetType().IsValueType
                    ? Equals(existingEvent, domainEvent)
                    : ReferenceEquals(existingEvent, domainEvent);
                if (same) return progress;

                _slots.RemoveRange(index, _slots.Count - index);
            }

            var created = new EventProgress();
            _slots.Add((domainEvent, created));
            return created;
        }

        public void TrimTo(int count)
        {
            if (_slots.Count > count)
                _slots.RemoveRange(count, _slots.Count - count);
        }
    }

    private sealed class EventProgress
    {
        public bool Done { get; set; }
        public global::System.Collections.Generic.HashSet<(global::System.Type Reaction, global::System.Type Contract)> Completed { get; } = new();
    }
}
