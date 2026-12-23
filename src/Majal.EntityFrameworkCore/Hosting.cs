using Majal;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection
{
    public static class MajalEntityFrameworkCoreExtensions
    {
        /// <summary>
        /// Stores the aggregates of the modules in <typeparamref name="TContext"/>, and makes the rows injectable as
        /// <c>IQueryable&lt;OrderRow&gt;</c> for queries, without tracking. The application has those modules, unless it names
        /// some with <see cref="MajalBuilder.Module{TModule}"/>.
        /// </summary>
        public static MajalBuilder UseEntityFrameworkCore<TContext>(this MajalBuilder majal, Action<DbContextOptionsBuilder> configure)
            where TContext : MajalDbContext
        {
            majal.Services.AddDbContext<TContext>(configure);
            majal.Services.TryAddScoped<MajalDbContext>(services => services.GetRequiredService<TContext>());
            majal.Services.TryAddScoped<IUnitOfWork, EfUnitOfWork>();
            var included = IncludedModules.Of(typeof(TContext));
            included.Accept(new Registration(majal.Services));
            (majal.Stored ??= new MajalModules()).AddAll(included);
            return majal;
        }

        private sealed class Registration(IServiceCollection services) : IModuleVisitor
        {
            void IModuleVisitor.Aggregate<TAggregate, TId, TRow>()
            {
                services.AddScoped<IRepository<TAggregate>, EfRepository<TAggregate, TId, TRow>>();
                services.AddScoped<IQueryable<TRow>>(provider => provider.GetRequiredService<MajalDbContext>().Set<TRow>().AsNoTracking());
            }
        }
    }
}
