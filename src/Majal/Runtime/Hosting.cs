using System.Security.Claims;
using Majal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Majal
{
    /// <summary>The modules of the application, each once, dependencies first.</summary>
    public sealed class MajalModules
    {
        private readonly List<Action<IModuleVisitor>> _describe = [];
        private readonly Dictionary<Type, string> _names = [];

        public IReadOnlyCollection<string> Names => _names.Values;

        public void Accept(IModuleVisitor visitor)
        {
            foreach (var describe in _describe) describe(visitor);
        }

        internal void Add<TModule>()
            where TModule : IModule
        {
            if (!_names.TryAdd(typeof(TModule), TModule.Name)) return;
            TModule.Describe(new Dependencies(this));
            _describe.Add(static visitor =>
            {
                visitor.Module<TModule>();
                TModule.Describe(visitor);
            });
        }

        private sealed class Dependencies(MajalModules modules) : IModuleVisitor
        {
            void IModuleVisitor.DependsOn<TModule>() => modules.Add<TModule>();
        }
    }

    /// <summary>Configures Majal; integration packages extend it.</summary>
    public sealed class MajalBuilder(IServiceCollection services, MajalModules modules)
    {
        public IServiceCollection Services { get; } = services;

        public MajalModules Modules { get; } = modules;

        /// <summary>Adds a module and the modules it depends on.</summary>
        public MajalBuilder Module<TModule>()
            where TModule : IModule
        {
            Modules.Add<TModule>();
            return this;
        }

        /// <summary>Wraps every slice in <typeparamref name="TBehavior"/>, inside those added before it.</summary>
        public MajalBuilder Behavior<TBehavior>()
            where TBehavior : class, IBehavior
        {
            Services.AddScoped<IBehavior, TBehavior>();
            return this;
        }
    }

    internal delegate Task RunSubscriber(IServiceProvider services, IDomainEvent domainEvent, CancellationToken cancellationToken);

    /// <summary>Which features follow which event.</summary>
    internal sealed class EventSubscribers : IModuleVisitor
    {
        private readonly Dictionary<Type, List<RunSubscriber>> _byEvent = [];

        public IReadOnlyList<RunSubscriber> Of(IDomainEvent domainEvent) => _byEvent.GetValueOrDefault(domainEvent.GetType()) ?? [];

        void IModuleVisitor.Subscriber<TSlice, TEvent>()
        {
            var slice = (SubscriberSlice<TEvent>)(object)new TSlice();
            if (!_byEvent.TryGetValue(typeof(TEvent), out var subscribers)) _byEvent[typeof(TEvent)] = subscribers = [];
            subscribers.Add(async (services, domainEvent, ct) =>
            {
                var result = await slice.RunAsync((TEvent)domainEvent, new SliceContext(services, new ClaimsPrincipal(new ClaimsIdentity())), ct);
                if (result is Refused refused) throw new InvalidOperationException($"{slice.Name} was refused ({refused.Code}): {refused.Message}");
            });
        }
    }

    /// <summary>
    /// Runs the subscribers in this process, right after the commit, each in a scope of its own. A crash loses the events:
    /// add a messaging package for a durable outbox.
    /// </summary>
    internal sealed class InProcessEventOutbox(IServiceScopeFactory scopes, EventSubscribers subscribers, ILogger<InProcessEventOutbox> logger) : IEventOutbox
    {
        private readonly List<IDomainEvent> _pending = [];

        public void Add(IDomainEvent domainEvent) => _pending.Add(domainEvent);

        public async Task PublishAsync(CancellationToken cancellationToken)
        {
            IDomainEvent[] events = [.. _pending];
            _pending.Clear();
            foreach (var domainEvent in events)
            {
                foreach (var run in subscribers.Of(domainEvent))
                {
                    try
                    {
                        await using var scope = scopes.CreateAsyncScope();
                        // The work is committed, so a caller that went away must not stop what follows from it.
                        await run(scope.ServiceProvider, domainEvent, CancellationToken.None);
                    }
                    catch (Exception exception)
                    {
                        logger.LogError(exception, "A subscriber of {Event} failed", domainEvent.GetType().Name);
                    }
                }
            }
        }
    }
}

namespace Microsoft.Extensions.DependencyInjection
{
    public static class MajalServiceCollectionExtensions
    {
        /// <summary>Adds the application's modules and the integrations they run on.</summary>
        public static IServiceCollection AddMajal(this IServiceCollection services, Action<MajalBuilder> configure)
        {
            var modules = new MajalModules();
            configure(new MajalBuilder(services, modules));

            var subscribers = new EventSubscribers();
            modules.Accept(subscribers);
            services.AddLogging();
            services.AddSingleton(modules);
            services.AddSingleton(subscribers);
            services.TryAddSingleton(TimeProvider.System);
            services.TryAddScoped<IEventOutbox, InProcessEventOutbox>();
            return services;
        }
    }
}
