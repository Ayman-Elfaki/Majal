using Majal;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection
{
    public static class MajalEntityFrameworkCoreExtensions
    {
        /// <summary>
        /// Stores the aggregates of the modules in <typeparamref name="TContext"/>, and makes the rows injectable as
        /// <c>IQueryable&lt;OrderRow&gt;</c> for queries, without tracking.
        /// </summary>
        public static MajalBuilder UseEntityFrameworkCore<TContext>(this MajalBuilder majal, Action<DbContextOptionsBuilder> configure)
            where TContext : MajalDbContext
        {
            majal.Services.AddDbContext<TContext>(configure);
            majal.Services.TryAddScoped<MajalDbContext>(services => services.GetRequiredService<TContext>());
            majal.Services.TryAddScoped<IUnitOfWork, EfUnitOfWork>();
            ModuleSet.Of(typeof(TContext)).Accept(new Registration(majal.Services));
            return majal;
        }

        private sealed class Registration(IServiceCollection services) : IModuleVisitor
        {
            void IModuleVisitor.Aggregate<TAggregate, TId, TRow>()
            {
                // One object behind every interface: two would not know of each other's snapshots.
                services.AddScoped<EfRepository<TAggregate, TId, TRow>>();
                services.AddScoped<IRepository<TAggregate, TId, TRow>>(provider => provider.GetRequiredService<EfRepository<TAggregate, TId, TRow>>());
                services.AddScoped<IRepository<TAggregate, TId>>(provider => provider.GetRequiredService<EfRepository<TAggregate, TId, TRow>>());
                services.AddScoped<IQueryable<TRow>>(provider => provider.GetRequiredService<MajalDbContext>().Set<TRow>().AsNoTracking());
            }
        }
    }
}
