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
/// <c>SaveChanges</c> itself. Reactions and their <see cref="IMajalEventDispatcher"/>s are resolved from the
/// provider given to the constructor, else from the context's <see cref="IMajalServicesContext.Services"/>, else from
/// the application service provider that created the context (set by <c>AddDbContext</c>). Both class and
/// <c>record struct</c> events are supported without reflection.
/// </remarks>
public sealed class MajalDomainEventInterceptor : global::Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
{
    /// <summary>How many rounds of reactions raising further events one save allows.</summary>
    public const int MaxReactionPasses = 8;

    // Per aggregate, the events seen and their reaction progress; an event is done once all of its reactions
    // completed, so a reaction that failed runs again on the next save while the ones that succeeded do not.
    private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<object, AggregateProgress> ProgressByAggregate = new();
    private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<global::Microsoft.EntityFrameworkCore.DbContext, object> Reacting = new();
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
            var (exactDispatchers, polymorphicDispatchers) = IndexDispatchers(
                (global::System.Collections.Generic.IEnumerable<IMajalEventDispatcher>?)
                services.GetService(typeof(global::System.Collections.Generic.IEnumerable<IMajalEventDispatcher>)));

            for (var pass = 0; ; pass++)
            {
                var pending = PendingEvents(context);
                if (pending.Count == 0) return;

                if (pass == MaxReactionPasses)
                    throw new global::System.InvalidOperationException(
                        $"Domain event reactions kept raising events after {MaxReactionPasses} rounds; check for a reaction cycle.");

                foreach (var (domainEvent, progress) in pending)
                {
                    if (exactDispatchers is not null && exactDispatchers.TryGetValue(domainEvent.GetType(), out var matched))
                    {
                        foreach (var dispatcher in matched)
                            await dispatcher.DispatchAsync(services, context, domainEvent, progress.Completed, cancellationToken).ConfigureAwait(false);
                    }

                    if (polymorphicDispatchers is not null)
                    {
                        foreach (var dispatcher in polymorphicDispatchers)
                        {
                            if (dispatcher.EventType.IsInstanceOfType(domainEvent))
                                await dispatcher.DispatchAsync(services, context, domainEvent, progress.Completed, cancellationToken).ConfigureAwait(false);
                        }
                    }

                    progress.Done = true;
                }
            }
        }
        finally
        {
            Reacting.Remove(context);
        }
    }

    private static (
        global::System.Collections.Generic.Dictionary<global::System.Type, global::System.Collections.Generic.List<IMajalEventDispatcher>>? Exact,
        global::System.Collections.Generic.List<IMajalEventDispatcher>? Polymorphic)
        IndexDispatchers(global::System.Collections.Generic.IEnumerable<IMajalEventDispatcher>? dispatchers)
    {
        if (dispatchers is null) return (null, null);

        global::System.Collections.Generic.Dictionary<global::System.Type, global::System.Collections.Generic.List<IMajalEventDispatcher>>? exact = null;
        global::System.Collections.Generic.List<IMajalEventDispatcher>? polymorphic = null;

        foreach (var dispatcher in dispatchers)
        {
            var eventType = dispatcher.EventType;
            if (eventType.IsSealed || eventType.IsValueType)
            {
                exact ??= new();
                if (!exact.TryGetValue(eventType, out var list))
                {
                    list = new();
                    exact[eventType] = list;
                }

                list.Add(dispatcher);
            }
            else
            {
                polymorphic ??= new();
                polymorphic.Add(dispatcher);
            }
        }

        return (exact, polymorphic);
    }

    private static void WarnNoServices(global::Microsoft.EntityFrameworkCore.DbContext context)
    {
        var logger = MajalInterceptorHelpers.CreateLogger<MajalDomainEventInterceptor>(context);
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
            if (entry.Entity is not IAggregate aggregate) continue;

            var aggregateProgress = ProgressByAggregate.GetValue(entry.Entity, static _ => new AggregateProgress());
            var index = 0;
            foreach (var domainEvent in aggregate.GetDomainEvents())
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

/// <summary>Zero-reflection dispatcher for <see cref="IDomainEventReaction{TEvent}"/>.</summary>
public sealed class MajalEventDispatcher<TEvent> : IMajalEventDispatcher
{
    /// <inheritdoc />
    public global::System.Type EventType => typeof(TEvent);

    /// <inheritdoc />
    public async global::System.Threading.Tasks.Task DispatchAsync(
        global::System.IServiceProvider services,
        object? context,
        object domainEvent,
        global::System.Collections.Generic.ISet<(global::System.Type Reaction, global::System.Type Contract)> completed,
        global::System.Threading.CancellationToken cancellationToken = default)
    {
        if (domainEvent is not TEvent typedEvent) return;

        var reactions = (global::System.Collections.Generic.IEnumerable<IDomainEventReaction<TEvent>>?)
            services.GetService(typeof(global::System.Collections.Generic.IEnumerable<IDomainEventReaction<TEvent>>));
        if (reactions is null) return;

        foreach (var reaction in reactions)
        {
            var key = (reaction.GetType(), typeof(IDomainEventReaction<TEvent>));
            if (completed.Contains(key)) continue;
            await reaction.ReactAsync(typedEvent, cancellationToken).ConfigureAwait(false);
            completed.Add(key);
        }
    }
}

/// <summary>Zero-reflection dispatcher for <see cref="IDomainEventReaction{TEvent, TContext}"/>.</summary>
public sealed class MajalEventDispatcher<TEvent, TContext> : IMajalEventDispatcher
{
    /// <inheritdoc />
    public global::System.Type EventType => typeof(TEvent);

    /// <inheritdoc />
    public async global::System.Threading.Tasks.Task DispatchAsync(
        global::System.IServiceProvider services,
        object? context,
        object domainEvent,
        global::System.Collections.Generic.ISet<(global::System.Type Reaction, global::System.Type Contract)> completed,
        global::System.Threading.CancellationToken cancellationToken = default)
    {
        if (domainEvent is not TEvent typedEvent || context is not TContext typedContext) return;

        var reactions = (global::System.Collections.Generic.IEnumerable<IDomainEventReaction<TEvent, TContext>>?)
            services.GetService(typeof(global::System.Collections.Generic.IEnumerable<IDomainEventReaction<TEvent, TContext>>));
        if (reactions is null) return;

        foreach (var reaction in reactions)
        {
            var key = (reaction.GetType(), typeof(IDomainEventReaction<TEvent, TContext>));
            if (completed.Contains(key)) continue;
            await reaction.ReactAsync(typedEvent, typedContext, cancellationToken).ConfigureAwait(false);
            completed.Add(key);
        }
    }
}

/// <summary>Registers domain event reactions along with their zero-reflection <see cref="IMajalEventDispatcher"/>.</summary>
public static class MajalDomainEventServiceCollectionExtensions
{
    /// <summary>Registers <typeparamref name="TReaction"/> for <typeparamref name="TEvent"/> and its dispatcher.</summary>
    public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddMajalDomainEventReaction<TEvent, TReaction>(
        this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)
        where TReaction : class, IDomainEventReaction<TEvent>
    {
        if (services is null) throw new global::System.ArgumentNullException(nameof(services));

        global::Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddEnumerable(
            services,
            global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Scoped<IDomainEventReaction<TEvent>, TReaction>());
        global::Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddEnumerable(
            services,
            global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Singleton<IMajalEventDispatcher, MajalEventDispatcher<TEvent>>());
        return services;
    }

    /// <summary>Registers <typeparamref name="TReaction"/> for <typeparamref name="TEvent"/> and <typeparamref name="TContext"/> along with its dispatcher.</summary>
    public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddMajalDomainEventReaction<TEvent, TContext, TReaction>(
        this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)
        where TReaction : class, IDomainEventReaction<TEvent, TContext>
    {
        if (services is null) throw new global::System.ArgumentNullException(nameof(services));

        global::Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddEnumerable(
            services,
            global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Scoped<IDomainEventReaction<TEvent, TContext>, TReaction>());
        global::Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddEnumerable(
            services,
            global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Singleton<IMajalEventDispatcher, MajalEventDispatcher<TEvent, TContext>>());
        return services;
    }
}
