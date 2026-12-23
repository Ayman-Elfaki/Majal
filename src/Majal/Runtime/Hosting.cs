using System.ComponentModel;
using System.Reflection;
using Majal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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
            ContributesAttribute[] contributions = [.. typeof(TModule).GetCustomAttributes<ContributesAttribute>()];
            Describe(new Dependencies(this));
            _describe.Add(visitor =>
            {
                visitor.Module<TModule>();
                Describe(visitor);
            });

            void Describe(IModuleVisitor visitor)
            {
                TModule.Describe(visitor);
                foreach (var contribution in contributions) contribution.Describe(visitor);
            }
        }

        internal void AddAll(MajalModules others) => others.Accept(new Copy(this));

        private sealed class Dependencies(MajalModules modules) : IModuleVisitor
        {
            void IModuleVisitor.DependsOn<TModule>() => modules.Add<TModule>();
        }

        private sealed class Copy(MajalModules modules) : IModuleVisitor
        {
            void IModuleVisitor.Module<TModule>() => modules.Add<TModule>();
        }
    }

    /// <summary>Configures Majal; integration packages extend it.</summary>
    public sealed class MajalBuilder(IServiceCollection services, MajalModules modules)
    {
        public IServiceCollection Services { get; } = services;

        public MajalModules Modules { get; } = modules;

        /// <summary>
        /// Adds a module and the modules it depends on. Without any, the application has all modules that its <c>DbContext</c>
        /// includes, so this is for a host or a test that runs only some of them.
        /// </summary>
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

        /// <summary>
        /// How long background work waits after each failure before it runs again; after the last it is given up. By default
        /// 1, 5 and 30 seconds.
        /// </summary>
        public MajalBuilder RetryAfter(params IReadOnlyList<TimeSpan> delays)
        {
            Background.RetryDelays = [.. delays];
            return this;
        }

        /// <summary>How background work is treated, for the packages that run it.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public BackgroundOptions Background { get; } = new();

        internal List<Action<BackgroundFeatures>> Finishers { get; } = [];

        /// <summary>The modules that a persistence stores; <see langword="null"/> when there is none.</summary>
        internal MajalModules? Stored { get; set; }

        /// <summary>Runs <paramref name="configure"/> once all modules are added, for packages that need to know them.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public MajalBuilder WithAllModules(Action<BackgroundFeatures> configure)
        {
            Finishers.Add(configure);
            return this;
        }
    }

    internal delegate Task<SliceResult> React(SliceContext context, IDomainEvent domainEvent, CancellationToken cancellationToken);

    /// <summary>Which features react to which event before the commit.</summary>
    internal sealed class EventReactions : IModuleVisitor
    {
        private readonly Dictionary<Type, List<React>> _byEvent = [];

        public IReadOnlyList<React> Of(IDomainEvent domainEvent) => _byEvent.GetValueOrDefault(domainEvent.GetType()) ?? [];

        void IModuleVisitor.Reaction<TSlice, TEvent>()
        {
            var slice = (ReactionSlice<TEvent>)(object)new TSlice();
            if (!_byEvent.TryGetValue(typeof(TEvent), out var reactions)) _byEvent[typeof(TEvent)] = reactions = [];
            reactions.Add((context, domainEvent, ct) => slice.HandleAsync((TEvent)domainEvent, context, ct));
        }
    }

    /// <summary>Fails for an aggregate without a repository, which the first request for it would do otherwise.</summary>
    internal sealed class StoreCheck(IServiceCollection services) : IModuleVisitor
    {
        private string _module = "";

        void IModuleVisitor.Module<TModule>() => _module = typeof(TModule).Name;

        void IModuleVisitor.Aggregate<TAggregate, TId, TRow>()
        {
            if (services.All(s => s.ServiceType != typeof(IRepository<TAggregate>) && s.ServiceType != typeof(IRepository<>)))
                throw new InvalidOperationException($"Nothing stores the {typeof(TAggregate).Name} of {_module}. Put [Include<{_module}>] on the DbContext of UseEntityFrameworkCore, or register an IRepository<{typeof(TAggregate).Name}> before AddMajal.");
        }
    }

    /// <summary>
    /// Registers the services that modules contain. What the application registered itself stays, so tests and hosts can
    /// replace what is behind a port.
    /// </summary>
    internal sealed class ServiceRegistration(IServiceCollection services) : IModuleVisitor
    {
        void IModuleVisitor.Service<TService, TImplementation>(bool isSingleton)
        {
            var lifetime = isSingleton ? ServiceLifetime.Singleton : ServiceLifetime.Scoped;
            services.TryAdd(new ServiceDescriptor(typeof(TImplementation), typeof(TImplementation), lifetime));
            // A service for two ports is still one object.
            if (typeof(TService) != typeof(TImplementation)) services.TryAdd(new ServiceDescriptor(typeof(TService), provider => provider.GetRequiredService<TImplementation>(), lifetime));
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
            var builder = new MajalBuilder(services, modules);
            configure(builder);
            if (builder.Stored is { } stored)
            {
                if (modules.Names.Count == 0) modules.AddAll(stored);
                if (modules.Names.Count == 0) throw new InvalidOperationException("The application has no modules. Name them on the DbContext, like [Include<SalesModule>].");
            }

            modules.Accept(new StoreCheck(services));
            var background = new BackgroundFeatures();
            modules.Accept(background);
            var reactions = new EventReactions();
            modules.Accept(reactions);
            modules.Accept(new ServiceRegistration(services));
            services.AddLogging();
            services.AddSingleton(modules);
            services.AddSingleton(background);
            services.AddSingleton(builder.Background);
            services.AddSingleton(reactions);
            services.TryAddScoped<Caller>();
            services.TryAddScoped<ICaller>(provider => provider.GetRequiredService<Caller>());
            services.TryAddScoped<DomainEvents>();
            services.TryAddScoped<WorkflowTimers>();
            services.TryAddSingleton(TimeProvider.System);
            services.TryAddScoped<SliceRun>();
            services.TryAddScoped<IJobs, Jobs>();
            foreach (var finish in builder.Finishers) finish(background);
            if (services.All(s => s.ServiceType != typeof(IOutbox)))
            {
                services.AddSingleton<InMemoryRunner>();
                services.AddHostedService(provider => provider.GetRequiredService<InMemoryRunner>());
                services.AddScoped<IOutbox, InMemoryOutbox>();
            }

            return services;
        }
    }
}
