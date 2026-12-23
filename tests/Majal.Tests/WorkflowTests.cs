using Majal.Tests.Infrastructure;
using Microsoft.CodeAnalysis;

namespace Majal.Tests;

/// <summary>Workflows, as they are written.</summary>
public sealed class WorkflowTests
{
    private const string Events = """
        namespace Shop;

        [Exposed] public sealed record Placed(OrderId Order, int Total) : IDomainEvent;
        [Exposed] public sealed record Settled(OrderId Order) : IDomainEvent;
        [Exposed] public sealed record Dropped(OrderId Order, OrderId Instead) : IDomainEvent;

        """;

    private const string Checkout = """
        [Workflow]
        public closed partial record Checkout
        {
            public OrderId Id { get; private init; }
            public DateTimeOffset PayBy { get; private init; }

            [Reacts<Placed>] private static Decision<Waiting>? Begin(Placed placed, TimeProvider clock)
            {
                if (placed.Total == 0) return null;
                return Start.Waiting(placed.Order, clock.GetUtcNow().AddMinutes(30));
            }

            [State("waiting")]
            public sealed partial record Waiting : Checkout
            {
                [Timeout(nameof(PayBy))] private Decision<Late> Remind(IJobs jobs) => Become.Late(1);
                [On<Settled>] private Decision<Done> Finish() => Become.Done();
                [Reacts<Dropped>(Id = nameof(Dropped.Order))] private Decision<Checkout>? Drop(Dropped dropped)
                {
                    if (dropped.Instead == Id) return null;
                    return Any(Become.Done());
                }
            }

            [State("late", Final = true), Ignores<Dropped>]
            public sealed partial record Late : Checkout
            {
                public int Reminders { get; private init; }
                [Timeout(Hours = 1.5, Minutes = 1)] private Decision<Late> Again() => Stay(this with { Reminders = Reminders + 1 });
                [On<Settled>] private Decision<Done> Finish(Settled settled, IJobs jobs) => Become.Done();
            }

            [State("done"), Ignores<Settled, Dropped>]
            public sealed partial record Done : Checkout;
        }
        """;

    /// <summary>A small workflow with something added to it or to its first state.</summary>
    private static string Flow(string waiting, string flow = "", string onWaiting = "", string onFlow = "", string outside = "") => $$"""
        {{Events}}
        {{outside}}
        [Workflow{{onFlow}}]
        public closed partial record Flow
        {
            public OrderId Id { get; private init; }
            public string? Note { get; private init; }
            [Factory] public static Decision<Waiting> Begin(OrderId id) => Start.Waiting(id, null);
            {{flow}}
            [State("waiting"){{onWaiting}}] public sealed partial record Waiting : Flow { {{waiting}} }
            [State("done")] public sealed partial record Done : Flow;
        }
        """;

    private const string Limit = "[Timeout(Hours = 1)] private Decision<Done> Stop() => Become.Done(); ";

    [Fact]
    public void Workflows_match_their_snapshot()
    {
        var result = GeneratorHarness.Run(Shop.Domain, Events + Checkout);

        result.AssertClean();
        Snapshot.Match(result);
    }

    [Theory]
    [InlineData("MJ501", "[On<Settled>] private async Task<Decision<Done>> Go() => Become.Done();")]
    [InlineData("MJ501", "[On<Settled>] private Decision<Done> Go(CancellationToken ct) => Become.Done();")]
    [InlineData("MJ501", "[On<Settled>] private Decision<Done> Go(Placed placed) => Become.Done();")]
    [InlineData("MJ501", "[On<Settled>] private void Go() { }")]
    [InlineData("MJ501", "[On<Settled>] private Decision<Order.Paid> Go() => throw new Exception();")]
    [InlineData("MJ501", "[Reacts<Placed>] private static Decision<Waiting> Go(Placed p) => throw new Exception();")]
    [InlineData("MJ501", "[Timeout(Hours = 1)] private Decision<Done>? Go() => Become.Done();")]
    [InlineData("MJ502", "[On<Dropped>] private Decision<Done> Go() => Become.Done();")]
    [InlineData("MJ502", "[On<Unrelated>] private Decision<Done> Go() => Become.Done();")]
    [InlineData("MJ502", "[On<Settled>(Id = \"Nope\")] private Decision<Done> Go() => Become.Done();")]
    [InlineData("MJ504", "[On<Settled>] private Decision<Done> Go() => Become.Done(); [On<Settled>] private Decision<Done> Leave() => Become.Done();")]
    [InlineData("MJ504", "[On<Settled, Settled>] private Decision<Done> Go() => Become.Done();")]
    [InlineData("MJ504", "[Reacts<Unrelated, Settled>] private Decision<Done> Go() => Become.Done(); [Reacts<Settled>] private Decision<Done> Leave() => Become.Done();")]
    // The one name holds for each of the events.
    [InlineData("MJ502", "[On<Settled, Dropped>] private Decision<Done> Go() => Become.Done();")]
    [InlineData("MJ502", "[On<Settled, Dropped>(Id = \"Instead\")] private Decision<Done> Go() => Become.Done();")]
    [InlineData("MJ501", "[On<Settled, Placed>] private Decision<Done> Go(Settled settled) => Become.Done();")]
    [InlineData("MJ315", "[On<Settled, Odd>] private Decision<Done> Go() => Become.Done();")]
    [InlineData("MJ504", "[Timeout(Hours = 1)] private Decision<Done> Go() => Become.Done(); [Timeout(Hours = 2)] private Decision<Done> Leave() => Become.Done();")]
    [InlineData("MJ505", "[Timeout] private Decision<Done> Go() => Become.Done();")]
    [InlineData("MJ505", "[Timeout(Hours = 0)] private Decision<Done> Go() => Become.Done();")]
    [InlineData("MJ505", "[Timeout(Hours = -1)] private Decision<Done> Go() => Become.Done();")]
    [InlineData("MJ505", "[Timeout(Days = 1e9)] private Decision<Done> Go() => Become.Done();")]
    [InlineData("MJ505", "[Timeout(\"Nope\")] private Decision<Done> Go() => Become.Done();")]
    [InlineData("MJ505", "[Timeout(nameof(Note))] private Decision<Done> Go() => Become.Done();")]
    [InlineData("MJ505", "[Timeout(nameof(At), Hours = 1)] private Decision<Done> Go() => Become.Done(); public DateTimeOffset At { get; private init; }")]
    [InlineData("MJ506", "[On<Settled>] private Decision<Done> Go() => Become.Done();")]
    [InlineData("MJ507", "[Transition] public Decision<Done> Go() => Become.Done();")]
    [InlineData("MJ315", "[On<Odd>] private Decision<Done> Go() => Become.Done();")]
    [InlineData("MJ107", "public Decision<Done> Go() => Become.Done();")]
    [InlineData("MJ113", "[Transition] public Decision<Waiting> Go() => Stay(this with { Deadline = null }); " + Limit)]
    public void Writing_a_step_wrongly(string error, string waiting) => AssertError(error, Flow(waiting,
        outside: "public sealed record Unrelated(int X) : IDomainEvent; public sealed record Odd(OrderId Order, object What) : IDomainEvent;"));

    [Theory]
    [InlineData("MJ503", "[Reacts<Settled>] private Decision<Flow> Go() => Stay(this);", "[On<Settled>] private Decision<Done> Go2() => Become.Done(); ")]
    [InlineData("MJ501", "[On<Settled>] private static Decision<Waiting> Go(Settled s) => Start.Waiting(s.Order, null);", "")]
    [InlineData("MJ118", "[Timeout(Hours = 1)] private Decision<Flow> Go() => Stay(this);", "")]
    public void Writing_the_workflow_wrongly(string error, string flow, string waiting) => AssertError(error, Flow(waiting, flow));

    [Theory]
    [InlineData("MJ118", ", Ignores<Settled>", "")]
    [InlineData("MJ118", ", Ignores<Settled, Settled>", "")]
    [InlineData("MJ118", ", Ignores<Dropped>", "[On<Dropped>(Id = \"Order\")] private Decision<Done> Go() => Become.Done(); ")]
    public void Ignoring_what_does_not_come(string error, string onWaiting, string waiting) => AssertError(error, Flow(waiting + Limit, onWaiting: onWaiting));

    /// <summary>What stands behind the first event of an attribute counts as much as the first.</summary>
    [Theory]
    [InlineData("Settled, Dropped", "Settled, Dropped")]
    [InlineData("Settled", "Settled", "Dropped", "Dropped")]
    [InlineData("Settled, Dropped", "Settled", "MJ506")]
    [InlineData("Settled, Dropped", "Dropped", "MJ506")]
    public void Every_event_of_an_attribute_counts(string followed, string ignored, string? alsoFollowed = null, string? alsoIgnored = null)
    {
        var expected = alsoFollowed == "MJ506" ? alsoFollowed : null;
        var second = expected is null && alsoFollowed is not null ? $", Reacts<{alsoFollowed}>(Id = \"Order\")" : "";
        var more = alsoIgnored is null ? "" : $", Ignores<{alsoIgnored}>";
        var code = Flow($"[Reacts<{followed}>(Id = \"Order\"){second}] private Decision<Done> Go() => Become.Done(); " + Limit)
            .Replace("[State(\"done\")]", $"[State(\"done\"), Ignores<{ignored}>{more}]");

        var result = GeneratorHarness.Run(Shop.Domain, code);

        Assert.Equal(expected is null ? [] : [expected], result.Problems.Select(p => p.Id));
        var module = result.GeneratedTrees.Single(t => t.FilePath.EndsWith("ShopModule.Module.g.cs")).ToString();
        Assert.Contains("Flow.Step_Settled, ", module);
        Assert.Contains("Flow.Step_Dropped, ", module);
    }

    /// <summary>An event that only a second place names is followed, so nothing says that nobody handles it.</summary>
    [Fact]
    public void The_second_event_is_handled()
    {
        var code = Flow("[Reacts<Settled, Dropped>(Id = \"Order\")] private Decision<Done> Go() => Become.Done(); " + Limit)
            .Replace("[State(\"done\")]", "[State(\"done\"), Ignores<Settled, Dropped>]").Replace("[Exposed] public sealed record Dropped", "public sealed record Dropped");

        GeneratorHarness.Run(Shop.Domain, code).AssertClean();
    }

    [Theory]
    [InlineData("MJ500", "[Workflow] public sealed partial record Bad { public OrderId Id { get; private init; } }")]
    [InlineData("MJ118", "[Aggregate] public closed partial record Bad { public OrderId Id { get; private init; } [State(\"a\", Final = true)] public sealed partial record A : Bad; }")]
    [InlineData("MJ118", "[Aggregate] public closed partial record Bad { public OrderId Id { get; private init; } [State(\"a\"), Ignores<Settled>] public sealed partial record A : Bad; }")]
    [InlineData("MJ118", "[Aggregate] public closed partial record Bad { public OrderId Id { get; private init; } [State(\"a\")] public sealed partial record A : Bad { [On<Settled>] private Decision<A> Go() => Stay(this); } }")]
    [InlineData("MJ118", "[Aggregate] public closed partial record Bad { public OrderId Id { get; private init; } [State(\"a\")] public sealed partial record A : Bad { [Timeout(Hours = 1)] private Decision<A> Go() => Stay(this); } }")]
    [InlineData("MJ118", "[On<Settled>(Id = \"Order\")] public static partial class Bad { [Handle] private static void Handle(Settled s) { } }")]
    [InlineData("MJ118", "[Workflow, Aggregate] public closed partial record Bad { public OrderId Id { get; private init; } [State(\"a\")] public sealed partial record A : Bad; }")]
    public void Using_workflow_attributes_elsewhere(string error, string code) => AssertError(error, Events + code);

    [Fact]
    public void A_workflow_outside_any_module() => AssertError("MJ400", """
        namespace Elsewhere;
        [Id] public readonly partial record struct FlowId;
        [Workflow] public closed partial record Flow { public FlowId Id { get; private init; } [State("a")] public sealed partial record A : Flow; }
        """);

    [Theory]
    [InlineData("[On<Settled>] private Decision<Done> Go() => Become.Done(); " + Limit, "[Ignores<Settled>]")]
    [InlineData("[On<Settled>] private Decision<Done>? Go(TimeProvider clock, Settled settled, IJobs jobs) => Become.Done(); " + Limit, "[Ignores<Settled>]")]
    [InlineData("[Timeout(nameof(At))] private Decision<Done> Go() => Become.Done(); public DateTimeOffset? At { get; private init; }", "", "id, null, null")]
    [InlineData("[Transition, Timeout(Seconds = 0.5)] public Decision<Done> Go() => Become.Done();")]
    [InlineData("[On<Dropped>(Id = nameof(Dropped.Instead))] private Decision<Done> Go() => Become.Done(); " + Limit, "[Ignores<Dropped>]")]
    public void Near_misses_are_fine(string waiting, string onDone = "", string arguments = "id, null") => GeneratorHarness.Run(Shop.Domain,
        Flow(waiting).Replace("[State(\"done\")]", $"[State(\"done\")]{onDone}").Replace("Start.Waiting(id, null)", $"Start.Waiting({arguments})")).AssertClean();

    [Fact]
    public void One_answer_can_serve_all_states() => GeneratorHarness.Run(Shop.Domain, Flow(Limit, """
        [On<Settled>] private Decision<Flow> Note1(Settled settled) => Stay(this with { Note = "settled" });
        """)).AssertClean();

    [Fact]
    public void One_attribute_can_ignore_for_all_states() => GeneratorHarness.Run(Shop.Domain,
        Flow("[On<Settled>] private Decision<Done> Go() => Become.Done(); " + Limit, onFlow: ", Ignores<Settled>")).AssertClean();

    [Fact]
    public void Editing_another_file_renders_no_step_again()
    {
        var compilation = GeneratorHarness.Compile(Shop.Domain, Events + Checkout, "namespace Shop; public static class Other { }");
        var driver = GeneratorHarness.CreateDriver().RunGenerators(compilation, TestContext.Current.CancellationToken);

        var edited = GeneratorHarness.Compile("", "", "namespace Shop; public static class Other { public const int X = 1; }");
        driver = driver.RunGenerators(compilation.ReplaceSyntaxTree(compilation.SyntaxTrees[2], edited.SyntaxTrees[2]), TestContext.Current.CancellationToken);

        var outputs = driver.GetRunResult().Results.SelectMany(r => r.TrackedOutputSteps).SelectMany(s => s.Value).SelectMany(s => s.Outputs);
        Assert.All(outputs, o => Assert.Equal(IncrementalStepRunReason.Cached, o.Reason));
    }

    private static void AssertError(string error, string code)
    {
        var problems = GeneratorHarness.Run(Shop.Domain, code).Problems;

        Assert.DoesNotContain(problems, p => p.Id.StartsWith("CS", StringComparison.Ordinal) && p.Location.SourceTree?.FilePath.EndsWith(".g.cs", StringComparison.Ordinal) == true);
        Assert.True(problems.Any(p => p.Id == error), $"Expected {error}, got:{Environment.NewLine}{string.Join(Environment.NewLine, problems)}");
    }
}
