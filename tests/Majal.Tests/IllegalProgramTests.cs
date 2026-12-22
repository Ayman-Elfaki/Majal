using Majal.Tests.Infrastructure;

namespace Majal.Tests;

/// <summary>
/// Programs the compiler has to stop, each with the error it gives, so a hole shows up as a failing test. A switch that
/// forgets a state (CS8509) is only a warning in C#, so it stops a build that treats warnings as errors.
/// </summary>
public sealed class IllegalProgramTests
{
    [Theory]
    [InlineData("CS1061", "static object F(Order.Paid order, PaymentId payment) => order.Pay(payment);")]
    [InlineData("CS0122", "static object F() => new Order.Open(OrderId.New(), null, null!);")]
    [InlineData("CS1729", "static object F() => new Order.Paid();")]
    [InlineData("CS0272", "static object F(Order.Open order) => order with { Lines = null! };")]
    [InlineData("CS0272", "static object F(Order.Open order) => order with { Version = 7 };")]
    [InlineData("CS0122", "static object F(Order.Open order, PaymentId payment) => order.Become.Paid(payment);")]
    [InlineData("CS0122", "static object F() => Order.Start.Open(OrderId.New(), null, null!);")]
    [InlineData("CS0272", "static void F(OrderRow row) => row.State = \"paid\";")]
    [InlineData("CS0122", "static object F() => new OrderRow();")]
    [InlineData("CS0122", "static object F() => new Sku(\"\");")]
    [InlineData("CS8509", "static int F(Order order) => order switch { Order.Open => 1 };")]
    [InlineData("CS8509", "static int F(Decision<Order.Open> decision) => decision switch { Accepted<Order.Open> => 1 };")]
    [InlineData("CS1729", "static NonEmptyList<int> F() => [];")]
    public void Using_an_aggregate_wrongly(string error, string code) => AssertError(error, $"namespace Shop; public static class Probe {{ {code} }}");

    [Fact]
    public void Moving_to_a_state_without_its_data() => AssertError("CS7036", """
        namespace Shop;
        [Id] public readonly partial record struct DoorId;
        [Aggregate] public closed partial record Door
        {
            public DoorId Id { get; private init; }
            [State("open")] public sealed partial record Open : Door { [Transition] public Decision<Locked> Lock() => Become.Locked(); }
            [State("locked")] public sealed partial record Locked : Door { public string Code { get; private init; } }
        }
        """);

    [Theory]
    [InlineData("MJ100", "[Aggregate] public sealed record Bad { public OrderId Id { get; private init; } }")]
    [InlineData("MJ101", "[Aggregate] public partial record Bad { public OrderId Id { get; private init; } }")]
    [InlineData("MJ101", "[Aggregate] public abstract partial record Bad { public OrderId Id { get; private init; } [State(\"a\")] public sealed partial record A : Bad; }")]
    [InlineData("MJ102", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public int Size { get; set; } }")]
    [InlineData("MJ102", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public int Size { get; init; } }")]
    [InlineData("MJ102", "[Aggregate] public sealed partial record Bad(int Size) { public OrderId Id { get; private init; } }")]
    [InlineData("MJ103", "[Aggregate] public sealed partial record Bad { public int Size { get; private init; } }")]
    [InlineData("MJ104", "[Aggregate] public closed partial record Bad { public OrderId Id { get; private init; } [State(\"a\")] public sealed partial record A : Bad { public int X { get; private init; } } [State(\"b\")] public sealed partial record B : Bad { public string X { get; private init; } } }")]
    [InlineData("MJ105", "[Aggregate] public closed partial record Bad { public OrderId Id { get; private init; } [State(\"a\")] public partial record A : Bad; }")]
    [InlineData("MJ106", "[Aggregate] public closed partial record Bad { public OrderId Id { get; private init; } [State(\"a\")] public sealed partial record A : Bad; [State(\"a\")] public sealed partial record B : Bad; }")]
    [InlineData("MJ107", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public static Decision<Bad> Make() => Start.New(OrderId.New()); }")]
    [InlineData("MJ107", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } internal Decision<Bad> Change() => Stay(this); }")]
    [InlineData("MJ107", "[Aggregate] public closed partial record Bad { public OrderId Id { get; private init; } [State(\"a\")] public sealed partial record A : Bad { public Decision<B> Move() => Become.B(); } [State(\"b\")] public sealed partial record B : Bad; }")]
    [InlineData("MJ108", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } [Factory] public Decision<Bad> Change() => Stay(this); }")]
    [InlineData("MJ108", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } [Transition] public static Decision<Bad> Make() => Start.New(OrderId.New()); }")]
    [InlineData("MJ108", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } [Transition] public int Size() => 1; }")]
    [InlineData("MJ108", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } [Transition] public Decision<Order.Open> Other(Order.Open order) => new Accepted<Order.Open>(order, []); }")]
    [InlineData("MJ200", "[Id] public partial record struct Bad;")]
    [InlineData("MJ200", "[ValueObject<string>] public partial record Bad;")]
    [InlineData("MJ300", "[Feature] public static partial class Bad;")]
    [InlineData("MJ301", "[Feature] public static partial class Bad { [Get(\"/x\")] public sealed record Request; [Handle] static int Handle(Request request) => 1; }")]
    [InlineData("MJ302", "[Feature] public static partial class Bad { [Get(\"/x\"), Public] public sealed record Request; [Handle] static int Handle([Load] string order) => 1; }")]
    [InlineData("MJ303", "[Feature] public static partial class Bad { [Get(\"/x\"), Public] public sealed record Request; [Handle] static int Handle([Load] Order order) => 1; }")]
    [InlineData("MJ304", "[Feature] public static partial class Bad { [Get(\"/x\"), Public] public sealed record Request { public int X { get; init; } } [Handle] static int Handle(Request request) => 1; }")]
    public void Declaring_something_wrongly(string error, string code) => AssertError(error, "namespace Shop; " + code);

    [Fact]
    public void A_missing_marker_is_the_only_error_shown()
    {
        var problems = GeneratorHarness.Run(Shop.Domain.Replace("[Transition] public Decision<Paid>", "public Decision<Paid>"), Shop.PayOrder).Problems;

        Assert.Equal("MJ107", Assert.Single(problems).Id);
    }

    [Fact]
    public void Private_helpers_need_no_marker() => GeneratorHarness.Run(Shop.Domain, """
        namespace Shop;
        [Aggregate] public sealed partial record Note
        {
            public OrderId Id { get; private init; }
            [Transition] public Decision<Note> Change() => Same();
            private Decision<Note> Same() => Stay(this);
        }
        """).AssertClean();

    private static void AssertError(string error, string code)
    {
        var problems = GeneratorHarness.Run(Shop.Domain, code).Problems;
        Assert.True(problems.Any(p => p.Id == error), $"Expected {error}, got:{Environment.NewLine}{string.Join(Environment.NewLine, problems)}");
    }
}
