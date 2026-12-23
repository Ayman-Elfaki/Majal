using Majal.FunctionalTests.Registration.Four;
using Majal.FunctionalTests.Registration.One;
using Majal.FunctionalTests.Registration.Three;
using Majal.FunctionalTests.Registration.Two;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Majal.FunctionalTests.Registration.One
{
    [Module("one")]
    public sealed partial class OneModule;

    [Id]
    public readonly partial record struct ThingId;

    [Aggregate]
    public sealed partial record OneThing
    {
        public ThingId Id { get; private init; }

        [Factory]
        public static Decision<OneThing> Make() => Start.New(ThingId.New());
    }
}

namespace Majal.FunctionalTests.Registration.Two
{
    [Module("two")]
    public sealed partial class TwoModule;

    [Id]
    public readonly partial record struct ThingId;

    [Aggregate]
    public sealed partial record TwoThing
    {
        public ThingId Id { get; private init; }

        [Factory]
        public static Decision<TwoThing> Make() => Start.New(ThingId.New());
    }
}

namespace Majal.FunctionalTests.Registration.Three
{
    [Module("three")]
    public sealed partial class ThreeModule;

    [Id]
    public readonly partial record struct ThingId;

    [Aggregate]
    public sealed partial record ThreeThing
    {
        public ThingId Id { get; private init; }

        [Factory]
        public static Decision<ThreeThing> Make() => Start.New(ThingId.New());
    }
}

namespace Majal.FunctionalTests.Registration.Four
{
    [Module("four")]
    public sealed partial class FourModule;

    [Id]
    public readonly partial record struct ThingId;

    [Aggregate]
    public sealed partial record FourThing
    {
        public ThingId Id { get; private init; }

        [Factory]
        public static Decision<FourThing> Make() => Start.New(ThingId.New());
    }
}

namespace Majal.FunctionalTests.Registration.One
{
    public interface IClockwork;

    public interface ISpring;

    [Service(Singleton = true), Service<IClockwork>(Singleton = true), Service<ISpring>(Singleton = true)]
    public sealed class Clockwork : IClockwork, ISpring;

    public interface IDesk;

    [Service<IDesk>]
    public sealed class Desk : IDesk;
}

namespace Majal.FunctionalTests
{
    [Include<OneModule>]
    public sealed class OneDb(DbContextOptions<OneDb> options) : MajalDbContext(options);

    [Include<OneModule, TwoModule>]
    public sealed class TwoDb(DbContextOptions<TwoDb> options) : MajalDbContext(options);

    [Include<OneModule, TwoModule, ThreeModule>]
    public sealed class ThreeDb(DbContextOptions<ThreeDb> options) : MajalDbContext(options);

    [Include<OneModule, TwoModule, ThreeModule, FourModule>]
    public sealed class FourDb(DbContextOptions<FourDb> options) : MajalDbContext(options);

    [Include<FourModule, ThreeModule>, Include<TwoModule>]
    public sealed class MixedDb(DbContextOptions<MixedDb> options) : MajalDbContext(options);

    public sealed class NoDb(DbContextOptions<NoDb> options) : MajalDbContext(options);

    /// <summary>What one attribute with several types has to mean at run time: each of them.</summary>
    public sealed class RegistrationTests
    {
        [Fact]
        public void A_context_stores_every_module_it_includes()
        {
            Assert.Equal(["OneThingRow"], RowsOf<OneDb>(o => new OneDb(o)));
            Assert.Equal(["OneThingRow", "TwoThingRow"], RowsOf<TwoDb>(o => new TwoDb(o)));
            Assert.Equal(["OneThingRow", "ThreeThingRow", "TwoThingRow"], RowsOf<ThreeDb>(o => new ThreeDb(o)));
            Assert.Equal(["FourThingRow", "OneThingRow", "ThreeThingRow", "TwoThingRow"], RowsOf<FourDb>(o => new FourDb(o)));
            Assert.Equal(["FourThingRow", "ThreeThingRow", "TwoThingRow"], RowsOf<MixedDb>(o => new MixedDb(o)));
        }

        private static MajalModules ModulesOf(Action<MajalBuilder> configure) =>
            (MajalModules)new ServiceCollection().AddMajal(configure).Single(s => s.ServiceType == typeof(MajalModules)).ImplementationInstance!;

        private static MajalBuilder Use<TContext>(MajalBuilder majal)
            where TContext : MajalDbContext => majal.UseEntityFrameworkCore<TContext>(db => db.UseSqlite("Data Source=:memory:"));

        [Fact]
        public void An_application_has_the_modules_of_its_context_unless_it_names_some()
        {
            Assert.Equal(["four", "three", "two"], ModulesOf(m => Use<MixedDb>(m)).Names.Order(StringComparer.Ordinal));
            Assert.Equal(["two"], ModulesOf(m => Use<MixedDb>(m).Module<TwoModule>()).Names);
            Assert.Equal(["two"], ModulesOf(m => Use<MixedDb>(m.Module<TwoModule>())).Names);
        }

        [Fact]
        public void A_module_that_nothing_stores_stops_the_start()
        {
            var error = Assert.Throws<InvalidOperationException>(() => ModulesOf(m => Use<TwoDb>(m).Module<ThreeModule>()));
            Assert.Equal("Nothing stores the ThreeThing of ThreeModule. Put [Include<ThreeModule>] on the DbContext of UseEntityFrameworkCore, or register an IRepository<ThreeThing> before AddMajal.", error.Message);
            Assert.StartsWith("Nothing stores the OneThing of OneModule.", Assert.Throws<InvalidOperationException>(() => ModulesOf(m => m.Module<OneModule>())).Message, StringComparison.Ordinal);
            Assert.Contains("no modules", Assert.Throws<InvalidOperationException>(() => ModulesOf(m => Use<NoDb>(m))).Message);

            // Unless the application stores it itself.
            var services = new ServiceCollection().AddScoped<IRepository<ThreeThing>>(_ => throw new NotSupportedException());
            services.AddMajal(m => Use<TwoDb>(m).Module<ThreeModule>());
        }

        [Fact]
        public async Task A_service_is_one_object_behind_all_its_ports()
        {
            await using var services = new ServiceCollection().AddMajal(m => Use<OneDb>(m)).BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
            await using var scope = services.CreateAsyncScope();

            var clockwork = services.GetRequiredService<Clockwork>();
            Assert.Same(clockwork, services.GetRequiredService<IClockwork>());
            Assert.Same(clockwork, scope.ServiceProvider.GetRequiredService<ISpring>());
            Assert.IsType<Desk>(scope.ServiceProvider.GetRequiredService<IDesk>());
        }

        private static IEnumerable<string> RowsOf<TContext>(Func<DbContextOptions<TContext>, TContext> create)
            where TContext : MajalDbContext
        {
            using var context = create(new DbContextOptionsBuilder<TContext>().UseSqlite("Data Source=:memory:").Options);
            return [.. context.Model.GetEntityTypes().Select(e => e.ClrType.Name).Where(n => n.EndsWith("ThingRow", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
        }
    }
}
