using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Majal.FunctionalTests.Storage
{
    [Module("storage")]
    public sealed partial class StorageModule;

    [Include<StorageModule>]
    public sealed class StorageDb(DbContextOptions<StorageDb> options) : MajalDbContext(options);

    [Id]
    public readonly partial record struct BoxId;

    [ValueObject<string>]
    public sealed partial record Label;

    [ValueObject<int>]
    public sealed partial record Weight;

    public enum Size
    {
        Small,
        Large,
    }

    public sealed record Point(int X, int Y);

    public sealed record Hints(string? Color, int? Rank);

    public sealed record Stop(Label Label, Size? Size, BoxId? Next);

    public sealed record Simple(
        string Text, bool Flag, char Letter, byte Byte, short Short, uint Unsigned, long Long, float Float, double Double, decimal Decimal,
        Guid Guid, DateTime Utc, DateTimeOffset Moment, DateOnly Date, TimeOnly Time, TimeSpan Span, Uri Link, Size Size);

    [Id]
    public readonly partial record struct PartId;

    public sealed record Kinds(Simple Simple, Weight Weight, BoxId Id, Weight? NoWeight, Size? NoSize, BoxId? NoId, string? NoText, Point? NoPoint, ValueList<Weight> Weights, NonEmptyList<Stop> Stops, ValueList<DateTimeOffset> Moments);

    public sealed record Deep(string Name, Kinds Kinds, ValueList<Point> Points, ValueList<Weight>? NoWeights);

    public sealed record Route(ValueList<Stop> Stops);

    /// <summary>Every kind of data an entity can have.</summary>
    [Entity]
    public sealed partial record Part(
        PartId Id, Point Point, Point? NoPoint, Hints Hints, Hints? NoHints, ValueList<string> Texts, ValueList<Weight> Weights, ValueList<Stop> Stops,
        NonEmptyList<int>? NoNumbers, Deep Deep, Deep? NoDeep, ValueList<Route> Routes, DateTimeOffset At, Weight? Weight);

    /// <summary>Every kind of property that MJ110 allows.</summary>
    [Aggregate]
    public closed partial record Box
    {
        public BoxId Id { get; private init; }

        public Simple Simple { get; private init; }

        [State("full")]
        public sealed partial record Full : Box
        {
            public ValueList<string> Texts { get; private init; }

            public ValueList<int> Numbers { get; private init; }

            public ValueList<Size> Sizes { get; private init; }

            public ValueList<BoxId> Boxes { get; private init; }

            public ValueList<Weight> Weights { get; private init; }

            public ValueList<DateTimeOffset> Moments { get; private init; }

            public ValueList<Stop> Stops { get; private init; }

            public ValueList<string>? NoTexts { get; private init; }

            public Deep Deep { get; private init; }

            public Deep? NoDeep { get; private init; }

            public ValueList<Route> Routes { get; private init; }

            public NonEmptyList<Route>? SomeRoutes { get; private init; }

            public NonEmptyList<Route>? NoRoutes { get; private init; }

            /// <summary>Only a full box has parts, so they go when it is emptied.</summary>
            public EntityList<Part> Parts { get; private init; }

            public Point Point { get; private init; }

            public Hints Hints { get; private init; }

            public Hints? NoHints { get; private init; }

            public Point? NoPoint { get; private init; }

            public BoxId? Parent { get; private init; }

            public Size? NoSize { get; private init; }

            public Weight? Weight { get; private init; }

            [Factory]
            public static Decision<Full> Fill(Simple simple, Size size, Deep deep, Route route, EntityList<Part> parts) => Start.Full(
                BoxId.New(), simple, ["a", "b"], [3, 1, 2], [size, Size.Small], [BoxId.New(), BoxId.New()], [Storage.Weight.Create(5)],
                [new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.FromHours(3))],
                [new Stop(Label.Create("s"), Size.Large, BoxId.New()), new Stop(Label.Create("t"), null, null)],
                null, deep, null, [route, new Route([])], NonEmptyList.Of(route), null, parts, new Point(1, 2),
                new Hints(null, null), null, null, BoxId.New(), null, Storage.Weight.Create(9));

            [Transition]
            public Decision<Empty> Clear() => Become.Empty();
        }

        [State("empty")]
        public sealed partial record Empty : Box;
    }
}

namespace Majal.FunctionalTests
{
    using Majal.FunctionalTests.Storage;

    /// <summary>What the analyzer lets into an aggregate has to survive the database.</summary>
    public abstract class StorageTests(ShopApp shop)
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        [Fact]
        public async Task Every_allowed_kind_of_property_is_stored()
        {
            var connection = shop.OtherConnectionString;
            await using var services = new ServiceCollection().AddMajal(majal => majal.Module<StorageModule>()
                    .UseEntityFrameworkCore<StorageDb>(db => _ = connection.StartsWith("Host=") ? db.UseNpgsql(connection) : db.UseSqlite(connection)))
                .BuildServiceProvider();
            var now = new DateTime(2026, 12, 22, 10, 30, 15, DateTimeKind.Utc);
            var simple = new Simple("text", true, 'x', 200, -5, 4_000_000_000, long.MaxValue, 1.5f, 2.25, 12.34m, Guid.NewGuid(), now, new DateTimeOffset(now),
                new DateOnly(2026, 12, 22), new TimeOnly(10, 30, 15), TimeSpan.FromMinutes(90), new Uri("https://example.com/a?b=c"), Size.Large);
            var stop = new Stop(Label.Create("s"), Size.Small, null);
            var kinds = new Kinds(simple, Weight.Create(3), BoxId.New(), null, null, null, null, null, [Weight.Create(1), Weight.Create(2)], NonEmptyList.Of(stop, new Stop(Label.Create("t"), null, BoxId.New())),
                [new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.FromHours(3))]);
            var deep = new Deep("deep", kinds, [new Point(1, 2), new Point(3, 4)], null);
            var route = new Route([stop]);
            Part Part(string text) => new(PartId.New(), new Point(5, 6), null, new Hints(null, null), null, [text, "b"], [Weight.Create(8)], [stop], null, deep, null,
                [route, new Route([])], new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.FromHours(3)), null);
            var fill = Box.Full.Fill(simple, Size.Large, deep, route, [Part("first"), Part("second")]);
            var box = fill.StateOrThrow();
            PartId[] parts = [.. box.Parts.Select(p => p.Id)];

            await InScopeAsync(async (db, boxes, unit) =>
            {
                await db.Database.EnsureCreatedAsync(Ct);
                box = boxes.Save(fill).StateOrThrow();
                Assert.Null(await unit.CommitAsync(Ct));
            });

            await InScopeAsync(async (db, boxes, unit) =>
            {
                var stored = Assert.IsType<Box.Full>(await boxes.FindAsync(box.Id, Ct));
                Assert.Equal(box.Simple, stored.Simple);
                Assert.Equal(box.Texts, stored.Texts);
                Assert.Equal(box.Numbers, stored.Numbers);
                Assert.Equal(box.Sizes, stored.Sizes);
                Assert.Equal(box.Boxes, stored.Boxes);
                Assert.Equal(box.Weights, stored.Weights);
                Assert.Equal(box.Moments, stored.Moments);
                Assert.Equal(box.Stops, stored.Stops);
                Assert.Null(stored.NoTexts);
                Assert.Equal(box.Deep, stored.Deep);
                Assert.Null(stored.NoDeep);
                Assert.Equal(box.Routes, stored.Routes);
                Assert.Equal(box.SomeRoutes, stored.SomeRoutes);
                Assert.Null(stored.NoRoutes);
                Assert.Equal(2, stored.Parts.Count);
                foreach (var (expected, part) in box.Parts.Zip(stored.Parts))
                {
                    // Entities are equal by id, so compare what they hold.
                    Assert.Equal(expected.Id, part.Id);
                    Assert.Equal((expected.Point, expected.Hints, expected.Texts, expected.Weights, expected.Stops), (part.Point, part.Hints, part.Texts, part.Weights, part.Stops));
                    Assert.Equal((expected.Deep, expected.Routes, expected.At), (part.Deep, part.Routes, part.At));
                    Assert.Equal((null, null, null, null, null), (part.NoPoint, part.NoHints, part.NoNumbers, part.NoDeep, part.Weight));
                }

                Assert.Equal(2, await db.Set<PartRow>().CountAsync(p => parts.Contains(p.Id), Ct));
                Assert.Equal(connection.StartsWith("Host=") ? "jsonb" : "TEXT", db.Model.FindEntityType(typeof(BoxRow))!.FindProperty("Deep")!.GetColumnType());
                Assert.Equal(box.Point, stored.Point);
                Assert.Equal(box.Hints, stored.Hints);
                Assert.Null(stored.NoHints);
                Assert.Null(stored.NoPoint);
                Assert.Equal(box.Parent, stored.Parent);
                Assert.Null(stored.NoSize);
                Assert.Equal(box.Weight, stored.Weight);

                _ = boxes.Save(stored.Clear());
                Assert.Null(await unit.CommitAsync(Ct));
            });

            await InScopeAsync(async (db, boxes, _) =>
            {
                Assert.IsType<Box.Empty>(await boxes.FindAsync(box.Id, Ct));
                Assert.Equal(0, await db.Set<PartRow>().CountAsync(p => parts.Contains(p.Id), Ct));
            });

            async Task InScopeAsync(Func<StorageDb, IRepository<Box, BoxId>, IUnitOfWork, Task> run)
            {
                await using var scope = services.CreateAsyncScope();
                await run(scope.ServiceProvider.GetRequiredService<StorageDb>(), scope.ServiceProvider.GetRequiredService<IRepository<Box, BoxId>>(),
                    scope.ServiceProvider.GetRequiredService<IUnitOfWork>());
            }
        }

        private sealed record Such(Expression<Func<BoxRow, bool>> Where) : ISpecification<BoxRow>;

        /// <summary>A state without a list has null in its row, or no rows in the table of the entities.</summary>
        [Fact]
        public async Task A_condition_on_a_list_that_a_state_lacks_means_the_same_before_the_commit_as_in_the_database()
        {
            var connection = shop.OtherConnectionString;
            await using var services = new ServiceCollection().AddMajal(majal => majal.Module<StorageModule>()
                    .UseEntityFrameworkCore<StorageDb>(db => _ = connection.StartsWith("Host=") ? db.UseNpgsql(connection) : db.UseSqlite(connection)))
                .BuildServiceProvider();
            var number = Random.Shared.NextInt64();
            var simple = new Simple("text", true, 'x', 1, 1, 1, number, 1, 1, 1, Guid.NewGuid(), DateTime.UtcNow, DateTimeOffset.UtcNow, default, default, default, new Uri("https://example.com"), Size.Large);
            var deep = new Deep("deep", new Kinds(simple, Weight.Create(3), BoxId.New(), null, null, null, null, null, [], NonEmptyList.Of(new Stop(Label.Create("t"), null, null)), []), [], null);
            var part = new Part(PartId.New(), new Point(5, 6), null, new Hints(null, null), null, [], [], [], null, deep, null, [], DateTimeOffset.UtcNow, null);
            Expression<Func<BoxRow, bool>>[] conditions =
            [
                row => row.Texts!.Count == 0,
                row => row.Texts!.Count != 2,
                row => row.Texts!.Count() == 0,
                row => row.Texts!.Count(t => t == "z") == 0,
                row => row.Texts!.Where(t => t == "z").Count() == 0,
                row => row.Texts!.Any(),
                row => !row.Texts!.Any(),
                row => row.Texts!.Any(t => t == "a"),
                row => !row.Texts!.Any(t => t == "a"),
                row => row.Texts!.All(t => t == "a"),
                row => row.Texts!.All(t => t != "z"),
                row => row.Texts!.Contains("a"),
                row => !row.Texts!.Contains("a"),
                row => row.Numbers!.Sum() == 0,
                row => row.Numbers!.Max() > 2,
                row => !(row.Numbers!.Max() > 2),
                row => row.Numbers!.Where(n => n > 5).Max() > 2,
                row => row.Numbers!.Average() > 1,
                row => row.Numbers!.First() == 3,
                row => row.Numbers!.First() != 3,
                row => row.Numbers!.OrderBy(n => n).First() == 1,
                row => row.Numbers![0] == 3,
                row => row.Numbers![7] == 3,
                row => row.Numbers![7] != 3,
                row => row.NoTexts!.Any(),
                row => row.NoTexts!.Count == 0,
                row => row.Parts.Max(p => p.Point.X) == 5,
                row => row.Parts.Max(p => p.Point.X) != 5,
                row => row.Parts.Any(p => p.Texts.Count == 0),
                row => row.Parts.Any(p => p.Texts.First() == "a"),
                row => row.Parts.Any(p => p.Texts.First() != "a"),
                row => row.Parts.Any(p => p.NoNumbers!.Count == 0),
                row => row.Parts.Any(p => p.NoNumbers!.Max() > 1),
                row => row.Parts.First().Point.X == 5,
                row => row.Parts.Count == 0,
                row => !row.Parts.Any(),
                row => row.Parts.All(p => p.Weight != null),
                row => row.Parts.Any(p => p.Weight == null),
                row => row.Point!.X == 1,
                row => row.Point!.X != 1,
                row => row.Point == null,
                row => row.Stops!.Count == 0,
                row => row.Stops!.Count() == 0,
                row => row.Stops!.Count(s => s.Next == null) == 0,
                row => row.Stops![0].Size == Size.Large,
                row => row.Stops![7].Size == Size.Large,
                row => row.Stops![7].Size != Size.Large,
                row => row.Stops!.First().Size != Size.Large,
                row => !row.Stops!.Any(),
                row => row.Stops!.All(s => s.Next != null),
                row => row.Stops!.Any(s => s.Next == null),
            ];

            await using (var first = services.CreateAsyncScope()) await first.ServiceProvider.GetRequiredService<StorageDb>().Database.EnsureCreatedAsync(Ct);
            await using var scope = services.CreateAsyncScope();
            var boxes = scope.ServiceProvider.GetRequiredService<IRepository<Box, BoxId, BoxRow>>();
            _ = boxes.Save(Box.Full.Fill(simple, Size.Large, deep, new Route([]), [part]));
            _ = boxes.Save(boxes.Save(Box.Full.Fill(simple, Size.Large, deep, new Route([]), [part with { Id = PartId.New() }])).StateOrThrow().Clear());
            var before = await AnswersAsync(boxes);
            Assert.Null(await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(Ct));
            await using var next = services.CreateAsyncScope();

            Assert.Equal(await AnswersAsync(next.ServiceProvider.GetRequiredService<IRepository<Box, BoxId, BoxRow>>()), before);

            async Task<string> AnswersAsync(IRepository<Box, BoxId, BoxRow> repository)
            {
                var answers = new List<string>();
                foreach (var condition in conditions)
                {
                    var found = (await repository.ListAsync(new Such(condition), 1000, Ct)).Where(b => b.Simple.Long == number);
                    answers.Add($"{condition}: {string.Join(", ", found.Select(b => b.GetType().Name).Order())}");
                }

                return string.Join('\n', answers);
            }
        }
    }
}
