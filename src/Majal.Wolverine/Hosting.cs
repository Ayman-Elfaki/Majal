using JasperFx.CodeGeneration;
using Majal;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Util;

namespace Microsoft.Extensions.DependencyInjection
{
    public static class MajalWolverineExtensions
    {
        /// <summary>
        /// Runs background work with Wolverine. What a feature asks for is stored in the transaction of its commit, so it
        /// survives a crash and never goes out without one, and a schedule runs once for all instances of the application.
        /// </summary>
        /// <param name="configure">
        /// Has to name the message store, which is the database of the <see cref="MajalDbContext"/>, like
        /// <c>o.PersistMessagesWithPostgresql(connection)</c>.
        /// </param>
        /// <remarks>
        /// <para>This is the application's <c>AddWolverine</c>, which works only once. Wolverine does not look for handlers of
        /// your own; for that, turn its conventional discovery on, and choose how it gets their code.
        /// Until then it warns at the start that it found no handlers and no pre-generated code, which is as it should be.</para>
        /// <para>Every feature has a local queue named after it, like <c>sales.IssueReceipt</c>. Work that keeps failing ends up
        /// in the dead letters, after the waits of <see cref="MajalBuilder.RetryAfter"/> or the rules you add here. Wolverine
        /// cancels a run after <c>DefaultExecutionTimeout</c>, which is a minute; raise it for longer jobs.</para>
        /// <para>With several instances, the work of one that crashed goes on after about <c>Durability.StaleNodeTimeout</c>, and
        /// a schedule starts only once they have agreed on who runs it. An occurrence that nobody was there for may still run
        /// late, once.</para>
        /// </remarks>
        public static MajalBuilder UseWolverine(this MajalBuilder majal, Action<WolverineOptions> configure) => majal.WithAllModules(features =>
        {
            if (majal.Services.All(s => s.ServiceType != typeof(MajalDbContext)))
                throw new InvalidOperationException("Work for the background is stored with the commit, so UseWolverine needs UseEntityFrameworkCore as well.");

            majal.Services.Replace(ServiceDescriptor.Scoped<IUnitOfWork, WolverineUnitOfWork>());
            majal.Services.AddScoped<WolverineOutbox>();
            majal.Services.AddScoped<IOutbox>(provider => provider.GetRequiredService<WolverineOutbox>());
            WolverineMessageNaming.InsertFirst<FeatureNaming>();
            majal.Services.AddWolverine(ExtensionDiscovery.ManualOnly, options =>
            {
                options.Discovery.DisableConventionalDiscovery();
                // The handlers here need no generated code, so the compiler that Wolverine asks for in development can stay away.
                options.CodeGeneration.TypeLoadMode = TypeLoadMode.Static;
                configure(options);
                foreach (var feature in features.All) FeatureNaming.Add(feature);
                majal.Modules.Accept(new Queues(options, features));
                // Rules are asked in order, so those of the application go first.
                if (majal.Background.RetryDelays is { Count: > 0 } delays) options.OnException<Exception>().ScheduleRetry([.. delays]);
            });
        });

        private sealed class Queues(WolverineOptions options, BackgroundFeatures features) : IModuleVisitor
        {
            void IModuleVisitor.Subscriber<TSlice, TEvent>() => Add<TSlice>();

            void IModuleVisitor.Job<TSlice, TJob>()
            {
                Add<TSlice>();
                if (features.Of(typeof(TSlice)).Schedule is not { } schedule) return;
                var message = new FeatureMessage<TSlice>(StoredJson.Write(schedule.Input, typeof(TJob)));
                options.Schedules.ScheduleRecurring(features.Of(typeof(TSlice)).Name, schedule.Cron, _ => message, schedule.TimeZone);
            }

            private void Add<TSlice>()
            {
                var feature = features.Of(typeof(TSlice));
                options.AddMessageHandler(new FeatureHandler<TSlice>(feature));
                options.PublishMessage<FeatureMessage<TSlice>>().ToLocalQueue(feature.Name);
                var queue = options.LocalQueue(feature.Name).UseDurableInbox();
                if (feature.Schedule is not null) queue.Sequential();
            }
        }
    }
}
