using Majal.Tests.Infrastructure;

namespace Majal.Tests;

/// <summary>
/// Programs that must not compile, each with the error that stops it, so a hole shows up as a failing test. None may
/// cause an error inside generated code, where nobody would look for their own mistake.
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
    [InlineData("MJ112", "static Decision<Order.Open> F(Order.Open order) => new Accepted<Order.Open>(order, []);")]
    [InlineData("MJ112", "static Accepted<Order.Open> F(Accepted<Order.Open> accepted, Order.Open order) => accepted with { State = order };")]
    [InlineData("MJ114", "static void F(Order.Open order, PaymentId payment) { order.Pay(payment); }")]
    [InlineData("MJ114", "static async Task F(Task<Decision<Order.Open>> decision) { await decision; }")]
    [InlineData("MJ115", "static int F(Order order) => order switch { Order.Open => 1 };")]
    [InlineData("MJ115", "static int F(Order order) => order switch { Order.Open => 1, Order.Paid p when p.Lines.Count > 1 => 2 };")]
    [InlineData("MJ115", "static int F(Decision<Order.Open> decision) => decision switch { Accepted<Order.Open> => 1 };")]
    [InlineData("MJ115", "static void F(Order order) { switch (order) { case Order.Open: break; } }")]
    [InlineData("MJ115", "static void F(Order order) { switch (order) { case Order.Open o: break; case Order.Paid p when p.Lines.Count > 1: break; } }")]
    [InlineData("MJ115", "static void F(Decision<Order.Open> decision) { switch (decision) { case Refused: break; } }")]
    [InlineData("MJ115", "static int F(SliceResult result) => result switch { Completed => 1, Refused => 2 };")]
    [InlineData("MJ116", "static int F(IQueryable<OrderRow> rows) => Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ExecuteDelete(rows);")]
    [InlineData("MJ116", "static int F(IQueryable<OrderRow> rows) => Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ExecuteUpdate(rows, s => s.SetProperty(o => o.State, \"paid\"));")]
    [InlineData("MJ116", "static void F(Microsoft.EntityFrameworkCore.DbContext db, OrderRow row) => db.Remove(row);")]
    [InlineData("MJ116", "static void F(Microsoft.EntityFrameworkCore.DbSet<OrderRow> rows, OrderRow row) => rows.Remove(row);")]
    [InlineData("MJ201", "static OrderId F() => default;")]
    [InlineData("MJ201", "static object F() => default(OrderId);")]
    [InlineData("MJ201", "static object F() => new OrderId();")]
    [InlineData("MJ201", "static void F(OrderId id = default) { }")]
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
    [InlineData("MJ101", "[Aggregate] public sealed partial record Bad(int Size) { public OrderId Id { get; private init; } }")]
    [InlineData("MJ102", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public int Size { get; } }")]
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
    [InlineData("MJ105", "[Aggregate] public closed partial record Bad { public OrderId Id { get; private init; } [State(\"a\")] public sealed partial record A : Bad; public sealed partial record B : Bad; }")]
    [InlineData("MJ105", "[Aggregate] public closed partial record Bad { public OrderId Id { get; private init; } [State(\"a\")] public sealed partial record A(int X) : Bad; }")]
    [InlineData("MJ109", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public int Version { get; private init; } }")]
    [InlineData("MJ109", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public string State { get; private init; } }")]
    [InlineData("MJ109", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public int Start { get; private init; } }")]
    [InlineData("MJ109", "[Aggregate] public closed partial record Bad { public OrderId Id { get; private init; } [State(\"a\")] public sealed partial record A : Bad { public string Become { get; private init; } } }")]
    [InlineData("MJ110", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public List<int> X { get; private init; } } public sealed record Loose(int A) { public int B { get; set; } } public sealed class Open;")]
    [InlineData("MJ110", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public int[] X { get; private init; } } public sealed record Loose(int A) { public int B { get; set; } } public sealed class Open;")]
    [InlineData("MJ110", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public object X { get; private init; } } public sealed record Loose(int A) { public int B { get; set; } } public sealed class Open;")]
    [InlineData("MJ110", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public ValueList<ValueList<int>> X { get; private init; } } public sealed record Loose(int A) { public int B { get; set; } } public sealed class Open;")]
    [InlineData("MJ110", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public Order.Open X { get; private init; } } public sealed record Loose(int A) { public int B { get; set; } } public sealed class Open;")]
    [InlineData("MJ110", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public Open X { get; private init; } } public sealed record Loose(int A) { public int B { get; set; } } public sealed class Open;")]
    [InlineData("MJ110", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public Loose X { get; private init; } } public sealed record Loose(int A) { public int B { get; set; } } public sealed class Open;")]
    [InlineData("MJ110", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public NonEmptyList<Loose> X { get; private init; } } public sealed record Loose(int A) { public int B { get; set; } } public sealed class Open;")]
    [InlineData("MJ110", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public IReadOnlyList<Line> X { get; private init; } } public sealed record Loose(int A) { public int B { get; set; } } public sealed class Open;")]
    [InlineData("MJ110", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public Outer X { get; private init; } } public sealed record Outer(Line Line);")]
    [InlineData("MJ110", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public Outer X { get; private init; } } public sealed record Outer(ValueList<string> Texts);")]
    [InlineData("MJ110", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public ValueList<string?> X { get; private init; } }")]
    [InlineData("MJ110", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public ValueList<int?> X { get; private init; } }")]
    [InlineData("MJ111", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } private int _count; public int Count() => _count; }")]
    [InlineData("MJ113", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } [Transition] public Decision<Bad> Change() => Stay(this with { Id = OrderId.New() }); }")]
    [InlineData("MJ113", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } [Transition] public Decision<Bad> Change() => Stay(this with { Version = 7 }); }")]
    [InlineData("MJ117", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } [Invariant] private Refused? X(int y) => null; }")]
    [InlineData("MJ117", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } [Invariant] private static Refused? X() => null; }")]
    [InlineData("MJ117", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } [Invariant] private bool X() => true; }")]
    [InlineData("MJ117", "[ValueObject<string>] public sealed partial record Bad { [Rule] private Refused? X(string v) => null; }")]
    [InlineData("MJ117", "[ValueObject<string>] public sealed partial record Bad { [Rule] private static bool X(string v) => true; }")]
    [InlineData("MJ117", "[ValueObject<string>] public sealed partial record Bad { [Rule] private static Refused? X(int v) => null; }")]
    [InlineData("MJ117", "[ValueObject<string>] public sealed partial record Bad { [Normalize] private static string? X(string v, int n) => v; }")]
    [InlineData("MJ117", "[ValueObject<string>] public sealed partial record Bad { [Normalize] private string X(string v) => v; }")]
    [InlineData("MJ117", "[Feature] public static partial class Bad { [Post(\"/x\"), Public] public sealed record Request(int A); [Handle] static Decision<Order.Open> Handle(Request request) => new Refused(\"no\", \"No.\"); [Validate] static bool X(Request r) => true; }")]
    [InlineData("MJ117", "[Feature] public static partial class Bad { [Post(\"/x\"), Public] public sealed record Request(int A); [Handle] static Decision<Order.Open> Handle(Request request) => new Refused(\"no\", \"No.\"); [Validate] static IEnumerable<Invalid> X(int r) => []; }")]
    [InlineData("MJ117", "[Feature] public static partial class Bad { [Post(\"/x\"), Public] public sealed record Request(int A); [Handle] static Decision<Order.Open> Handle(Request request) => new Refused(\"no\", \"No.\"); [Respond] static int X(Request r) => 1; }")]
    [InlineData("MJ117", "[Feature] public static partial class Bad { [Post(\"/x\"), Public] public sealed record Request(int A); [Handle] static Decision<Order.Open> Handle(Request request) => new Refused(\"no\", \"No.\"); [Respond] static void X(Order.Open o) { } }")]
    [InlineData("MJ118", "[Feature] public static partial class Bad { [Post(\"/x\"), Public] public sealed record Request(int A); [Handle] static Decision<Order.Open> Handle(Request request) => new Refused(\"no\", \"No.\"); [Validate] static IEnumerable<Invalid> X(Request r) => []; [Validate] static IEnumerable<Invalid> Y(Request r) => []; }")]
    [InlineData("MJ118", "[ValueObject<string>] public sealed partial record Bad { [Normalize] static string X(string v) => v; [Normalize] static string Y(string v) => v; }")]
    [InlineData("MJ118", "public static class Bad { [Transition] static int X() => 1; }")]
    [InlineData("MJ118", "public static class Bad { [Invariant] static int X() => 1; }")]
    [InlineData("MJ118", "public static class Bad { [Rule] static int X() => 1; }")]
    [InlineData("MJ118", "public static class Bad { [Handle] static int X() => 1; }")]
    [InlineData("MJ118", "public static class Bad { [Validate] static int X() => 1; }")]
    [InlineData("MJ118", "public static class Bad { static int X([Load] Order order) => 1; }")]
    [InlineData("MJ118", "[State(\"a\")] public sealed partial record Bad;")]
    [InlineData("MJ118", "[Get(\"/x\"), Public] public sealed record Bad;")]
    [InlineData("MJ118", "public sealed record Went(OrderId Id) : IDomainEvent; [Feature] public static partial class Bad { [On<Went>] static void Handle(Went went) { } [Validate] static IEnumerable<Invalid> X(Went went) => []; }")]
    [InlineData("MJ119", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public Bad Same() => this; }")]
    [InlineData("MJ119", "[Aggregate] public closed partial record Bad { public OrderId Id { get; private init; } [State(\"a\")] public sealed partial record A : Bad { internal A Same() => this; } }")]
    [InlineData("MJ200", "[Id] public partial record struct Bad;")]
    [InlineData("MJ200", "[ValueObject<string>] public partial record Bad;")]
    [InlineData("MJ300", "[Feature] public static partial class Bad;")]
    [InlineData("MJ301", "[Feature] public static partial class Bad { [Get(\"/x\")] public sealed record Request; [Handle] static int Handle(Request request) => 1; }")]
    [InlineData("MJ302", "[Feature] public static partial class Bad { [Get(\"/x\"), Public] public sealed record Request; [Handle] static int Handle([Load] string order) => 1; }")]
    [InlineData("MJ303", "[Feature] public static partial class Bad { [Get(\"/x\"), Public] public sealed record Request; [Handle] static int Handle([Load] Order order) => 1; }")]
    [InlineData("MJ304", "[Feature] public static partial class Bad { [Get(\"/x\"), Public] public sealed record Request { public int X { get; init; } } [Handle] static int Handle(Request request) => 1; }")]
    [InlineData("MJ305", "[Feature] public static partial class Bad { [Get(\"/x\"), Public] public sealed record Request(OrderId Id); [Handle] static Decision<Order.Paid> Handle(Request request, [Load] Order.Open order) => order.Pay(PaymentId.New()); }")]
    [InlineData("MJ306", "[Feature] public static partial class Bad { [Get(\"/x/{a}\"), Public] public sealed record Request(int A); [Handle] static int Handle(Request r) => 1; } [Feature] public static partial class Worse { [Get(\"X/{b}/\"), Public] public sealed record Request(int B); [Handle] static int Handle(Request r) => 1; }")]
    [InlineData("MJ307", "[Feature] public static partial class Bad { [Get(\"/x/{order:guid}\"), Public] public sealed record Request(OrderId Id); [Handle] static int Handle(Request r) => 1; }")]
    [InlineData("MJ308", "[Feature] public static partial class Bad { [Post(\"/x\"), Public, Authorize<Anyone>] public sealed record Request(int A); [Handle] static int Handle(Request r) => 1;  }")]
    [InlineData("MJ309", "[Feature] public static partial class Bad { [Post(\"/x\"), Get(\"/x\"), Public] public sealed record Request(int A); [Handle] static int Handle(Request r) => 1;  }")]
    [InlineData("MJ309", "[Feature] public static partial class Bad { [Post(\"/x\"), Public] public sealed record Request(int A); [Handle] static int Handle(Request r) => 1; [Get(\"/y\"), Public] public sealed record Other(int A); }")]
    [InlineData("MJ309", "[Feature] public static partial class Bad { [Post(\"/x\"), Public] public sealed record Request(int A); [Handle] static int Handle(Request r) => 1; [On<Went>] static void On(Went went) { } } public sealed record Went(OrderId Id) : IDomainEvent;")]
    [InlineData("MJ309", "[Feature] public static partial class Bad { [On<Went>, On<Left>] static void On(Went went) { } } public sealed record Went(OrderId Id) : IDomainEvent; public sealed record Left(OrderId Id) : IDomainEvent;")]
    [InlineData("MJ118", "[Feature] public static partial class Bad { [On<Went>] static void On(Went went) { } [Handle] static void Handle(Went went) { } } public sealed record Went(OrderId Id) : IDomainEvent;")]
    [InlineData("MJ304", "[Feature] public static partial class Bad { [Post(\"/x\"), Public] public sealed record Request(Part A); [Handle] static int Handle(Request r) => 1;  } public sealed record Part { public string City { get; init; } = \"\"; }")]
    [InlineData("MJ304", "[Feature] public static partial class Bad { [Post(\"/x\"), Public] public sealed record Request(Part A); [Handle] static int Handle(Request r) => 1;  } public sealed record Part(string Street) { public string? City { get; init; } }")]
    [InlineData("MJ304", "[Feature] public static partial class Bad { [Post(\"/x\"), Public] public sealed record Request(NonEmptyList<Part> A); [Handle] static int Handle(Request r) => 1;  } public sealed record Part(Inner? Inner); public sealed record Inner(int X) { public int Y { get; set; } }")]
    [InlineData("MJ304", "[Feature] public static partial class Bad { [Post(\"/x\"), Public] public sealed record Request(Part? A); [Handle] static int Handle(Request r) => 1;  } public readonly record struct Part(int X);")]
    [InlineData("MJ303", "[Feature] public static partial class Bad { [Post(\"/x\"), Public] public sealed record Request(OrderId Id); [Handle] static Decision<Order.Paid> Handle(Request r, [Load(Id = \"Nope\")] Order.Open order) => order.Pay(PaymentId.New());  }")]
    [InlineData("MJ303", "[Feature] public static partial class Bad { [Post(\"/x\"), Public] public sealed record Request(OrderId Id, int Other); [Handle] static Decision<Order.Paid> Handle(Request r, [Load(Id = \"Other\")] Order.Open order) => order.Pay(PaymentId.New());  }")]
    [InlineData("MJ310", "[Feature] public static partial class Bad { [Post(\"/x\"), Public] public sealed record Request(OrderId Id); [Handle] static Decision<Order.Paid> Handle(Request r, [Load(Version = \"Nope\")] Order.Open order) => order.Pay(PaymentId.New());  }")]
    [InlineData("MJ310", "[Feature] public static partial class Bad { [Post(\"/x\"), Public] public sealed record Request(OrderId Id, string Version); [Handle] static Decision<Order.Paid> Handle(Request r, [Load(Version = \"Version\")] Order.Open order) => order.Pay(PaymentId.New());  }")]
    [InlineData("MJ117", "[Feature] public static partial class Bad { [Post(\"/x\"), Public] public sealed record Request(OrderId Id); [Handle] static Decision<Order.Paid> Handle(Request r, [Load] Order.Open order) => order.Pay(PaymentId.New()); [Respond] static Task<int> X(Order.Paid order) => Task.FromResult(1); }")]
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

    [Theory]
    [InlineData("MJ400", "namespace Elsewhere { [Id] public readonly partial record struct AId; [Aggregate] public sealed partial record A { public AId Id { get; private init; } } }")]
    [InlineData("MJ400", "namespace Shopping; [Feature] public static partial class Bad { [Get(\"/x\"), Public] public sealed record Request; [Handle] static int Handle(Request request) => 1; }")]
    [InlineData("MJ401", "namespace Shop; [Module(\"other\")] public sealed partial class OtherModule;")]
    [InlineData("MJ402", "namespace Other; [Module(\"shop\")] public sealed partial class OtherModule;")]
    public void Placing_something_wrongly(string error, string code) => AssertError(error, code);

    [Theory]
    [InlineData("public static int F(Order order) => order switch { Order.Open or Order.Paid => 1 };")]
    [InlineData("public static int F(Order order) => order switch { Order.Open => 1, _ => 2 };")]
    [InlineData("public static void F(Order order) { switch (order) { case Order.Open: break; case Order.Paid { } paid: break; } }")]
    [InlineData("public static void F(Order order) { switch (order) { case Order.Open: break; default: break; } }")]
    [InlineData("public static void F(Decision<Order.Open> d) { switch (d) { case Accepted<Order.Open>: break; case Refused: break; } }")]
    [InlineData("public static int F(SliceResult result) => result switch { Completed => 1, Refused or Rejected or Unauthenticated => 2 };")]
    [InlineData("public static void F(Order order) { switch (order) { case Order.Paid: break; case not Order.Paid: break; } }")]
    [InlineData("public static int F(Order order) => order switch { Order.Paid => 1, not Order.Paid => 2 };")]
    [InlineData("public static void F(DayOfWeek day) { switch (day) { case DayOfWeek.Monday: break; } }")]
    [InlineData("public static void F(Order.Open order, PaymentId payment) { _ = order.Pay(payment); }")]
    [InlineData("public static object F() => new Accepted<string>(\"x\", []);")]
    [InlineData("public static OrderId? F() => default;")]
    [InlineData("public static void F(List<OrderRow> rows, OrderRow row) => rows.Add(row);")]
    public void Near_misses_are_fine(string code) => GeneratorHarness.Run(Shop.Domain, $"namespace Shop; public static class Probe {{ {code} }}").AssertClean();

    private static void AssertError(string error, string code)
    {
        var problems = GeneratorHarness.Run(Shop.Domain, code).Problems;
        Assert.DoesNotContain(problems, p => p.Id.StartsWith("CS", StringComparison.Ordinal) && p.Location.SourceTree?.FilePath.EndsWith(".g.cs", StringComparison.Ordinal) == true);
        Assert.True(problems.Any(p => p.Id == error), $"Expected {error}, got:{Environment.NewLine}{string.Join(Environment.NewLine, problems)}");
    }
}
