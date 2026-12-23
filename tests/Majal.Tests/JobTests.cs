using Majal.Tests.Infrastructure;

namespace Majal.Tests;

/// <summary>Jobs and subscribers, as they are written.</summary>
public sealed class JobTests
{
    private const string Jobs = """
        namespace Shop;

        [Job]
        public static partial class RemindBuyer
        {
            public sealed partial record Input(OrderId Order, int Attempt = 1);

            [Handle]
            private static Decision<Order.Open>? Handle(Input input, [Load] Order.Open? order, IJobs jobs)
            {
                if (order is not null) jobs.Schedule(input with { Attempt = input.Attempt + 1 }, TimeSpan.FromHours(1));
                return null;
            }
        }

        [Job(Cron = "0 9 * * SUN-THU", TimeZone = "Asia/Riyadh")]
        public static partial class CountOrders
        {
            public sealed partial record Input(int Days = 1);

            [Handle] private static Task Handle(Input input, IQueryable<OrderRow> orders) => Task.CompletedTask;
        }
        """;

    private static string Feature(string trigger, string members) => $"namespace Shop; [{trigger}] public static partial class F {{ {members} }}";

    [Fact]
    public void Jobs_match_their_snapshot()
    {
        var result = GeneratorHarness.Run(Shop.Domain, Jobs);

        result.AssertClean();
        Snapshot.Match(result);
    }

    [Theory]
    [InlineData("MJ100", "Job", "public sealed record Input; [Handle] static void Handle(Input i) { }")]
    [InlineData("MJ314", "Job", "public sealed partial class Input; [Handle] static void Handle(Input i) { }")]
    [InlineData("MJ314", "Job", "public partial record Input<T>(T Value); [Handle] static void Handle(Input<int> i) { }")]
    [InlineData("MJ315", "Job", "public sealed partial record Input(object Value); [Handle] static void Handle(Input i) { }")]
    [InlineData("MJ315", "Job", "public sealed partial record Input(List<int> Values); [Handle] static void Handle(Input i) { }")]
    [InlineData("MJ315", "Job", "public sealed partial record Input(ValueList<string?> Values); [Handle] static void Handle(Input i) { }")]
    [InlineData("MJ315", "Job", "public sealed partial record Input(int X) { public int Y { get; init; } } [Handle] static void Handle(Input i) { }")]
    [InlineData("MJ315", "On<F.Went>", "public sealed record Went(Exception Why) : IDomainEvent; [Handle] static void Handle(Went went) { }")]
    [InlineData("MJ315", "On<F.Went>", "public abstract record Base(object What) : IDomainEvent; public sealed record Went(int X, object What) : Base(What); [Handle] static void Handle(Went went) { }")]
    [InlineData("MJ315", "On<F.Went>", "public abstract record Base : IDomainEvent { public int Y { get; init; } } public sealed record Went(int X) : Base; [Handle] static void Handle(Went went) { }")]
    [InlineData("MJ316", "Job(Cron = \"every day\")", "public sealed partial record Input; [Handle] static void Handle(Input i) { }")]
    [InlineData("MJ316", "Job(Cron = \"61 * * * *\")", "public sealed partial record Input; [Handle] static void Handle(Input i) { }")]
    [InlineData("MJ316", "Job(Cron = \"0 9 * *\")", "public sealed partial record Input; [Handle] static void Handle(Input i) { }")]
    [InlineData("MJ316", "Job(TimeZone = \"Asia/Riyadh\")", "public sealed partial record Input; [Handle] static void Handle(Input i) { }")]
    [InlineData("MJ316", "Job(Cron = \"0 9 * * *\")", "public sealed partial record Input(int Days); [Handle] static void Handle(Input i) { }")]
    [InlineData("MJ317", "Get<Anyone>(\"/f\")", "public sealed record Request; [Handle] static int Handle(Request r, IJobs jobs) => 1;")]
    [InlineData("MJ300", "Job", "public sealed partial record Input;")]
    [InlineData("MJ312", "Job", "public sealed partial record Input; [Handle] static void Handle(Input i) { } } } namespace Shop.More { using Shop; [Post<Anyone>(\"/f\")] public static partial class F { public sealed record Request(int X); [Handle] static int Handle(Request r) => 1;", "blocks")]
    public void Writing_a_job_wrongly(string error, string trigger, string members, string? note = null)
    {
        var code = Feature(trigger, members);
        if (note == "blocks") code = "namespace Shop.Deeper { using Shop; " + code["namespace Shop; ".Length..] + " }";
        var problems = GeneratorHarness.Run(Shop.Domain, code).Problems;

        Assert.DoesNotContain(problems, p => p.Id.StartsWith("CS", StringComparison.Ordinal) && p.Location.SourceTree?.FilePath.EndsWith(".g.cs", StringComparison.Ordinal) == true);
        Assert.True(problems.Any(p => p.Id == error), $"Expected {error}, got:{Environment.NewLine}{string.Join(Environment.NewLine, problems)}");
    }

    [Fact]
    public void A_job_outside_a_feature_is_useless() =>
        Assert.Contains(GeneratorHarness.Run(Shop.Domain, "namespace Shop; [Job] public sealed partial record Input;").Problems, p => p.Id == "MJ320");

    [Theory]
    [InlineData("Job", "public sealed partial record Input; [Handle] static void Handle(Input i) { }")]
    [InlineData("Job", "public sealed partial record Input(OrderId Order, Sku? Sku, NonEmptyList<Line> Lines, DateTimeOffset? At, DayOfWeek Day); [Handle] static Refused? Handle(Input i) => null;")]
    [InlineData("On<F.Went>", "public abstract record Base(OrderId Id) : IDomainEvent; public sealed record Went(OrderId Id, int X) : Base(Id); [Handle] static void Handle(Went went) { }")]
    [InlineData("Job(Cron = \"*/5 * * * * *\")", "public sealed partial record Input; [Handle] static void Handle(Input i) { }")]
    [InlineData("Job(Cron = \"0 0 L * *\")", "public sealed partial record Input(bool Dry = false); [Handle] static Task Handle(Input i, CancellationToken ct) => Task.CompletedTask;")]
    [InlineData("On<Went>", "[Id] public readonly partial record struct ItemId; [Entity] public sealed partial record Item(ItemId Id);", "entity")]
    [InlineData("Post<Anyone>(\"/f\")", "public sealed record Request(int X); [Handle] static int Handle(Request r, IJobs jobs) => 1;")]
    public void Near_misses_are_fine(string trigger, string members, string? note = null) => GeneratorHarness.Run(Shop.Domain, note == "entity"
        ? $"namespace Shop; {members} public sealed record Went(EntityList<Item> Items) : IDomainEvent; [{trigger}] public static partial class F {{ [Handle] static void Handle(Went went) {{ }} }}"
        : Feature(trigger, members)).AssertClean();
}
