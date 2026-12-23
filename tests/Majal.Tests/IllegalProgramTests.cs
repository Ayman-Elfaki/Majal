using Majal.Tests.Infrastructure;

namespace Majal.Tests;

/// <summary>
/// Programs that must not compile, each with the error that stops it, so a hole shows up as a failing test. None may
/// cause an error inside generated code, where nobody would look for their own mistake.
/// </summary>
public sealed class IllegalProgramTests
{
    /// <summary>What is not read from the request would be lost in silence.</summary>
    [Theory]
    [InlineData("public abstract record Sorted { public string? By { get; init; } } public sealed record Request(int A) : Sorted;")]
    [InlineData("public abstract record Of(int A); public sealed record Request(int A) : Of(A);")]
    [InlineData("public abstract record Mine : PageRequest; public sealed record Request(int A) : Mine;")]
    [InlineData("public sealed record Request(int Size) : PageRequest;")]
    [InlineData("public sealed record Part(int X) : PageRequest; public sealed record Request(Part A);")]
    public void A_request_with_data_in_another_base(string request) =>
        AssertError("MJ304", $"namespace Shop; [Post<Anyone>(\"/x\")] public static partial class Bad {{ {request} static int Handle(Request r) => 1; }}");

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
    [InlineData("MJ114", "static async Task F(IRepository<Order> orders, OrderId id, PaymentId payment) { await orders.ChangeAsync(id, (Order.Open o) => o.Pay(payment)); }")]
    [InlineData("MJ114", "static async Task F(IUnitOfWork unit) { await unit.CommitAsync(); }")]
    [InlineData("MJ114", "static async Task F(IUnitOfWork unit) { await unit.CommitAsync().ConfigureAwait(false); }")]
    [InlineData("MJ114", "static Refused? Check() => null; static void F() { Check(); }")]
    [InlineData("CS0311", "static Task F(IRepository<Order> orders, Guid id, PaymentId payment) => orders.ChangeAsync(id, (Order.Open o) => o.Pay(payment));")]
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

    [Theory]
    [InlineData("CS0311", "Task F(IRepository<Order> orders, NoteId id) => orders.FindAsync(id);")]
    [InlineData("CS0311", "Task F(IRepository<Order> orders, OrderId? id) => orders.FindAsync(id);")]
    [InlineData("CS0311", "Task F(IRepository<Order> orders, Guid id) => orders.FindAsync(id);")]
    [InlineData("CS0311", "Task F(IRepository<Order> orders) => orders.FindAsync(new AllNotes());")]
    [InlineData("CS0311", "Task F(IRepository<Order> orders) => orders.ListAsync(new AllNotes(), 10);")]
    [InlineData("CS0311", "object F(IRepository<Order> orders, Decision<Note> note) => orders.Save(note);")]
    [InlineData("CS0311", "object? F(IRepository<OrderRow>? rows) => rows;")]
    [InlineData("", "async Task<Note?> F(IRepository<Note> notes, NoteId id) => await notes.FindAsync(id) ?? await notes.FindAsync(new AllNotes(), includeHidden: true) ?? (await notes.ListAsync(new AllNotes(), 1))[0];")]
    public void Finding_by_what_belongs_to_another_aggregate(string error, string code)
    {
        var program = $$"""
            namespace Shop;
            [Id] public readonly partial record struct NoteId;
            [Aggregate] public sealed partial record Note { public NoteId Id { get; private init; } }
            public sealed record AllNotes : ISpecification<NoteRow> { public System.Linq.Expressions.Expression<Func<NoteRow, bool>> Where => row => true; }
            public static class Probe { public static {{code}} }
            """;
        if (error.Length > 0) AssertError(error, program);
        else GeneratorHarness.Run(Shop.Domain, program).AssertClean();
    }

    /// <summary>A task of a refusal is a task as well, so C# lets it pass as one that has nothing to say.</summary>
    [Theory]
    [InlineData("[On<Went>] public static partial class Follow { private static Task Handle(Went went, Desk desk) => desk.CancelAsync(went.Id); }")]
    [InlineData("[On<Went>] public static partial class Follow { private static Task Handle(Went went, Desk desk) { return desk.CancelAsync(went.Id); } }")]
    [InlineData("[On<Went>] public static partial class Follow { private static Task Handle(Went went, Desk desk) => desk.DecideAsync(went.Id); }")]
    [InlineData("[On<Went>] public static partial class Follow { private static void Handle(Went went, Desk desk) { desk.CancelAsync(went.Id); } }")]
    [InlineData("[On<Went>] public static partial class Follow { private static void Handle(Went went, Desk desk) { desk.DecideAsync(went.Id); } }")]
    [InlineData("[On<Went>] public static partial class Follow { private static void Handle(Went went, Desk desk) => desk.CancelAsync(went.Id); }")]
    [InlineData("[Service] public sealed class Office(Desk desk) { public Task CloseAsync(OrderId id) => desk.CancelAsync(id); }")]
    [InlineData("[On<Went>] public static partial class Follow { private static Task<Refused?> Handle(Went went, Desk desk) => desk.CancelAsync(went.Id); }", false)]
    [InlineData("[On<Went>] public static partial class Follow { private static Task Handle(Went went, Desk desk) => desk.TellAsync(went.Id); }", false)]
    [InlineData("[On<Went>] public static partial class Follow { private static void Handle(Went went, Desk desk) { _ = desk.CancelAsync(went.Id); } }", false)]
    [InlineData("[On<Went>] public static partial class Follow { private static async Task<Refused?> Handle(Went went, Desk desk) { var both = new[] { desk.CancelAsync(went.Id), desk.CancelAsync(went.Id) }; await Task.WhenAll(both); return await both[0] ?? await both[1]; } }", false)]
    [InlineData("public static class Probe { static Task ThrowsAsync(Func<Task> act) => act(); public static Task F(Desk desk, OrderId id) => ThrowsAsync(() => desk.CancelAsync(id)); }", false)]
    public void A_refusal_inside_a_task_counts_too(string code, bool isLost = true)
    {
        const string desk = """
            namespace Shop;
            [Exposed] public sealed record Went(OrderId Id) : IDomainEvent;
            [Service] public sealed class Desk
            {
                public Task<Refused?> CancelAsync(OrderId id) => Task.FromResult<Refused?>(null);
                public Task<Decision<Order.Open>> DecideAsync(OrderId id) => throw new NotSupportedException();
                public Task<string> TellAsync(OrderId id) => Task.FromResult("");
            }

            """;
        if (isLost) Assert.Equal("MJ114", Assert.Single(GeneratorHarness.Run(Shop.Domain, desk + code).Problems).Id);
        else GeneratorHarness.Run(Shop.Domain, desk + code).AssertClean();
    }

    [Theory]
    [InlineData("static Refused Tell() => new(\"no\", \"No.\"); static void F() { Tell(); }")]
    [InlineData("static Refused? Check() => null; static void F() { _ = Check(); }")]
    [InlineData("static Refused? F(IRepository<Order> orders, Order.Open order, PaymentId payment) => orders.Save(order.Pay(payment)).Refusal;")]
    public void A_refusal_that_is_no_surprise_can_be_left(string code) => GeneratorHarness.Run(Shop.Domain, $"namespace Shop; public static class Probe {{ {code} }}").AssertClean();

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
    [InlineData("MJ117", "[Post<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request(int A); static Decision<Order.Open> Handle(Request request) => new Refused(\"no\", \"No.\"); [Validate] static bool X(Request r) => true; }")]
    [InlineData("MJ117", "[Post<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request(int A); static Decision<Order.Open> Handle(Request request) => new Refused(\"no\", \"No.\"); [Validate] static IEnumerable<Invalid> X(int r) => []; }")]
    [InlineData("MJ117", "[Post<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request(int A); static Decision<Order.Open> Handle(Request request) => new Refused(\"no\", \"No.\"); [Respond] static int X(Request r) => 1; }")]
    [InlineData("MJ117", "[Post<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request(int A); static Decision<Order.Open> Handle(Request request) => new Refused(\"no\", \"No.\"); [Respond] static void X(Order.Open o) { } }")]
    [InlineData("MJ118", "[Post<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request(int A); static Decision<Order.Open> Handle(Request request) => new Refused(\"no\", \"No.\"); [Validate] static IEnumerable<Invalid> X(Request r) => []; [Validate] static IEnumerable<Invalid> Y(Request r) => []; }")]
    [InlineData("MJ118", "[ValueObject<string>] public sealed partial record Bad { [Normalize] static string X(string v) => v; [Normalize] static string Y(string v) => v; }")]
    [InlineData("MJ118", "public static class Bad { [Transition] static int X() => 1; }")]
    [InlineData("MJ118", "public static class Bad { [Invariant] static int X() => 1; }")]
    [InlineData("MJ118", "public static class Bad { [Rule] static int X() => 1; }")]
    [InlineData("MJ320", "public static class Bad { static void Handle(Went went) { } } public sealed record Went(OrderId Id) : IDomainEvent;")]
    [InlineData("MJ320", "public static class Bad { public static int Handle(OrderId id, [Load(Id = \"Id\")] Order order) => 1; }")]
    [InlineData("MJ118", "public static class Bad { [Validate] static int X() => 1; }")]
    [InlineData("MJ118", "public static class Bad { static int X([Load] Order order) => 1; }")]
    [InlineData("MJ118", "[State(\"a\")] public sealed partial record Bad;")]
    [InlineData("MJ320", "[Get<Anyone>(\"/x\")] public sealed record Bad;")]
    [InlineData("MJ118", "public sealed record Went(OrderId Id) : IDomainEvent; [On<Went>] public static partial class Bad { static void Handle(Went went) { } [Validate] static IEnumerable<Invalid> X(Went went) => []; }")]
    [InlineData("MJ119", "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } public Bad Same() => this; }")]
    [InlineData("MJ119", "[Aggregate] public closed partial record Bad { public OrderId Id { get; private init; } [State(\"a\")] public sealed partial record A : Bad { internal A Same() => this; } }")]
    [InlineData("MJ200", "[Id] public partial record struct Bad;")]
    [InlineData("MJ200", "[ValueObject<string>] public partial record Bad;")]
    [InlineData("MJ300", "[Get<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request; }")]
    // Who may send a request is part of saying that there is one.
    [InlineData("CS0305", "[Get(\"/x\")] public static partial class Bad { public sealed record Request; static int Handle(Request request) => 1; }")]
    [InlineData("MJ300", "[Get<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request; static Task<int> HandleAsync() => Task.FromResult(1); }")]
    [InlineData("MJ302", "[Get<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request; static int Handle([Load] string order) => 1; }")]
    [InlineData("MJ303", "[Get<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request; static int Handle(Order order) => 1; }")]
    [InlineData("MJ304", "[Get<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request { public int X { get; init; } } static int Handle(Request request) => 1; }")]
    [InlineData("MJ305", "[Get<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request(OrderId Id); static Decision<Order.Paid> Handle(Request request, Order.Open order) => order.Pay(PaymentId.New()); }")]
    [InlineData("MJ306", "[Get<Anyone>(\"/x/{a}\")] public static partial class Bad { public sealed record Request(int A); static int Handle(Request r) => 1; } [Get<Anyone>(\"X/{b}/\")] public static partial class Worse { public sealed record Request(int B); static int Handle(Request r) => 1; }")]
    [InlineData("MJ307", "[Get<Anyone>(\"/x/{order:guid}\")] public static partial class Bad { public sealed record Request(OrderId Id); static int Handle(Request r) => 1; }")]
    [InlineData("CS0311", "[Post<Anyone, Somebody>(\"/x\")] public static partial class Bad { public sealed record Request(int A); static int Handle(Request r) => 1; }")]
    [InlineData("MJ309", "[Post<Anyone>(\"/x\"), Get<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request(int A); static int Handle(Request r) => 1; public sealed partial record Input; } public sealed record Went(OrderId Id) : IDomainEvent; public sealed record Left(OrderId Id) : IDomainEvent;")]
    [InlineData("MJ309", "[Post<Anyone>(\"/x\"), Post<Somebody>(\"/x\")] public static partial class Bad { public sealed record Request(int A); static int Handle(Request r) => 1; public sealed partial record Input; } public sealed record Went(OrderId Id) : IDomainEvent; public sealed record Left(OrderId Id) : IDomainEvent;")]
    [InlineData("MJ309", "[Post<Anyone>(\"/x\"), Job] public static partial class Bad { public sealed record Request(int A); static int Handle(Request r) => 1; public sealed partial record Input; } public sealed record Went(OrderId Id) : IDomainEvent; public sealed record Left(OrderId Id) : IDomainEvent;")]
    [InlineData("MJ309", "[Job, On<Went>] public static partial class Bad { public sealed record Request(int A); static int Handle(Request r) => 1; public sealed partial record Input; } public sealed record Went(OrderId Id) : IDomainEvent; public sealed record Left(OrderId Id) : IDomainEvent;")]
    [InlineData("MJ309", "[On<Went>, Reacts<Left>] public static partial class Bad { public sealed record Request(int A); static int Handle(Request r) => 1; public sealed partial record Input; } public sealed record Went(OrderId Id) : IDomainEvent; public sealed record Left(OrderId Id) : IDomainEvent;")]
    [InlineData("MJ309", "[On<Went>, On<Left>] public static partial class Bad { public sealed record Request(int A); static int Handle(Request r) => 1; public sealed partial record Input; } public sealed record Went(OrderId Id) : IDomainEvent; public sealed record Left(OrderId Id) : IDomainEvent;")]
    [InlineData("MJ309", "[On<Went, Left>] public static partial class Bad { public sealed record Request(int A); static int Handle(Request r) => 1; public sealed partial record Input; } public sealed record Went(OrderId Id) : IDomainEvent; public sealed record Left(OrderId Id) : IDomainEvent;")]
    [InlineData("MJ309", "[Reacts<Went, Left>, Post<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request(int A); static int Handle(Request r) => 1; public sealed partial record Input; } public sealed record Went(OrderId Id) : IDomainEvent; public sealed record Left(OrderId Id) : IDomainEvent;")]
    [InlineData("MJ309", "[On<Went>] [Post<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request(int A); static int Handle(Request r) => 1; } public sealed record Went(OrderId Id) : IDomainEvent;")]
    // The shape of a feature.
    [InlineData("MJ320", "[On<Went>] public static partial class Bad { static void Handle(IDomainEvent any) { } } public sealed record Went(OrderId Id) : IDomainEvent;")]
    [InlineData("MJ320", "[Get<Anyone>(\"/x\")] public static partial class Bad { public sealed record Query; static int Handle(Query request) => 1; }")]
    [InlineData("MJ320", "[Job] public static partial class Bad { public sealed partial record Request; static void Handle(Request request) { } }")]
    [InlineData("MJ320", "[Get<Anyone>(\"/x\")] public sealed partial class Bad { public sealed record Request; static int Handle(Request request) => 1; }")]
    [InlineData("MJ320", "public static partial class Bad { [Job] public sealed partial record Input; static void Handle(Input input) { } }")]
    [InlineData("MJ320", "public static partial class Bad { [Post<Anyone>(\"/x\")] public sealed record Request(int A); static int Handle(Request request) => 1; }")]
    [InlineData("MJ320", "public static partial class Bad { public sealed record Request(int A); static int Handle(Request request) => 1; }")]
    [InlineData("MJ320", "[On<Went, Left>] public sealed partial class Bad; public sealed record Went(OrderId Id) : IDomainEvent; public sealed record Left(OrderId Id) : IDomainEvent;")]
    [InlineData("MJ320", "[On<Went>] public static partial class Bad { static void Handle(Left left) { } } public sealed record Went(OrderId Id) : IDomainEvent; public sealed record Left(OrderId Id) : IDomainEvent;")]
    [InlineData("MJ320", "[Post<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request(int A); static int Handle(Request r, Went went) => 1; } public sealed record Went(OrderId Id) : IDomainEvent;")]
    [InlineData("MJ100", "[Get<Anyone>(\"/x\")] public static class Bad { public sealed record Request; static int Handle(Request request) => 1; }")]
    [InlineData("MJ118", "public static partial class Bad { [On<Went>] static void Handle(Went went) { } } public sealed record Went(OrderId Id) : IDomainEvent;")]
    [InlineData("MJ118", "[On<Went>(Id = \"Id\")] public static partial class Bad { static void Handle(Went went) { } } public sealed record Went(OrderId Id) : IDomainEvent;")]
    [InlineData("MJ300", "[On<Went>] public static partial class Bad { static void Handle(Went went) { } static void Handle(Went went, Order order) { } } public sealed record Went(OrderId Id) : IDomainEvent;")]
    [InlineData("MJ304", "[Post<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request(Part A); static int Handle(Request r) => 1;  } public sealed record Part { public string City { get; init; } = \"\"; }")]
    [InlineData("MJ304", "[Post<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request(Part A); static int Handle(Request r) => 1;  } public sealed record Part(string Street) { public string? City { get; init; } }")]
    [InlineData("MJ304", "[Post<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request(NonEmptyList<Part> A); static int Handle(Request r) => 1;  } public sealed record Part(Inner? Inner); public sealed record Inner(int X) { public int Y { get; set; } }")]
    [InlineData("MJ304", "[Post<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request(Part? A); static int Handle(Request r) => 1;  } public readonly record struct Part(int X);")]
    [InlineData("MJ303", "[Post<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request(OrderId Id); static Decision<Order.Paid> Handle(Request r, [Load(Id = \"Nope\")] Order.Open order) => order.Pay(PaymentId.New());  }")]
    [InlineData("MJ303", "[Post<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request(OrderId Id, int Other); static Decision<Order.Paid> Handle(Request r, [Load(Id = \"Other\")] Order.Open order) => order.Pay(PaymentId.New());  }")]
    [InlineData("MJ310", "[Post<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request(OrderId Id); static Decision<Order.Paid> Handle(Request r, [Load(Version = \"Nope\")] Order.Open order) => order.Pay(PaymentId.New());  }")]
    [InlineData("MJ310", "[Post<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request(OrderId Id, string Version); static Decision<Order.Paid> Handle(Request r, [Load(Version = \"Version\")] Order.Open order) => order.Pay(PaymentId.New());  }")]
    [InlineData("MJ117", "[Post<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request(OrderId Id); static Decision<Order.Paid> Handle(Request r, Order.Open order) => order.Pay(PaymentId.New()); [Respond] static Task<int> X(Order.Paid order) => Task.FromResult(1); }")]
    public void Declaring_something_wrongly(string error, string code) => AssertError(error, "namespace Shop; " + code);

    private const string Specs = """
        namespace Shop;
        public sealed record WithNote(string Note) : ISpecification<OrderRow> { public System.Linq.Expressions.Expression<Func<OrderRow, bool>> Where => row => row.State == Note; }
        public sealed record AnyOf(OrderId? Id, int Size = 3) : ISpecification<OrderRow> { public System.Linq.Expressions.Expression<Func<OrderRow, bool>> Where => row => row.Version > Size; }
        public sealed record Every : ISpecification<OrderRow> { public System.Linq.Expressions.Expression<Func<OrderRow, bool>> Where => row => true; }
        public sealed record Mine(ICaller Caller, System.Security.Claims.ClaimsPrincipal User, TimeProvider Clock) : ISpecification<OrderRow> { public System.Linq.Expressions.Expression<Func<OrderRow, bool>> Where => row => true; }
        [Aggregate] public sealed partial record Note { public OrderId Id { get; private init; } }
        public sealed record NoteSpec(string Note) : ISpecification<NoteRow> { public System.Linq.Expressions.Expression<Func<NoteRow, bool>> Where => row => true; }
        public sealed class NoRecord(string note) : ISpecification<OrderRow> { public System.Linq.Expressions.Expression<Func<OrderRow, bool>> Where => row => row.State == note; }
        public abstract record Unfinished : ISpecification<OrderRow> { public System.Linq.Expressions.Expression<Func<OrderRow, bool>> Where => row => true; }
        public sealed record Closed : ISpecification<OrderRow> { private Closed() { } public System.Linq.Expressions.Expression<Func<OrderRow, bool>> Where => row => true; }
        public sealed class MayPay : IPolicy<Order> { public bool Allows(System.Security.Claims.ClaimsPrincipal user, Order order) => true; }
        """;

    private static string Loading(string input, string parameter, string access = "Anyone") =>
        $"namespace Shop; [Post<{access}>(\"/find\")] public static partial class Find {{ public sealed record Request({input}); static int Handle(Request r, {parameter}) => 1; }}";

    [Theory]
    // The specification has to fit the aggregate and the input.
    [InlineData("MJ318", "string Note", "[Load<NoteSpec>] Order.Open x", "it is no ISpecification<OrderRow>")]
    [InlineData("MJ318", "string Other", "[Load<WithNote>] Order.Open x", "the input has no 'Note' for it")]
    [InlineData("MJ318", "int Note", "[Load<WithNote>] Order.Open x", "its 'Note' is a string, but that of the input is a int")]
    [InlineData("MJ318", "string? Note", "[Load<WithNote>] Order.Open x", "its 'Note' cannot be null, but that of the input can")]
    [InlineData("MJ318", "int Id", "[Load<AnyOf>] Order.Open x", "its 'Id' is a OrderId?, but that of the input is a int")]
    [InlineData("MJ318", "OrderId Id, string Size", "[Load<AnyOf>] Order.Open x", "its 'Size' is a int, but that of the input is a string")]
    [InlineData("MJ318", "string Note", "[Load<NoRecord>] Order.Open x", "it has to be a record that is not abstract")]
    [InlineData("MJ318", "string Note", "[Load<Unfinished>] Order.Open x", "it has to be a record that is not abstract")]
    [InlineData("MJ318", "string Note", "[Load<Closed>] Order.Open x", "it has to be a positional record")]
    // A list has a limit, and nothing else does.
    [InlineData("MJ319", "string Note", "[Load<WithNote>] IReadOnlyList<Order.Open> x", "a list needs a Limit")]
    [InlineData("MJ319", "string Note", "[Load<WithNote>(Limit = 0)] IReadOnlyList<Order.Open> x", "a list needs a Limit")]
    [InlineData("MJ319", "string Note, long Seen", "[Load<WithNote>(Limit = 5, Version = \"Seen\")] IReadOnlyList<Order.Open> x", "a Version is that of one aggregate")]
    [InlineData("MJ319", "string Note", "[Load<WithNote>(Limit = 5)] Order.Open x", "a Limit is for an IReadOnlyList")]
    [InlineData("MJ319", "string Note", "[Load<WithNote>] Batch<Order.Open> x", "a list needs a Limit")]
    // What holds for every load.
    [InlineData("MJ302", "OrderId Id", "Batch<Order.Open> x", "or with a specification an IReadOnlyList or Batch of them")]
    [InlineData("MJ311", "string Note", "[Load<WithNote>(Limit = 5)] Batch<Order.Open> x", "", "MayPay")]
    [InlineData("MJ302", "string Note", "[Load<WithNote>(Limit = 5)] List<Order.Open> x", "or with a specification an IReadOnlyList or Batch of them")]
    [InlineData("MJ302", "string Note", "[Load<WithNote>(Limit = 5)] IReadOnlyList<string> x", "")]
    [InlineData("MJ302", "OrderId Id", "IReadOnlyList<Order.Open> x", "")]
    [InlineData("MJ302", "OrderId Id", "IEnumerable<Order> x", "")]
    [InlineData("MJ302", "OrderId Id", "Order.Open[] x", "")]
    [InlineData("MJ302", "OrderId Id", "[Load(Id = \"Id\")] IReadOnlyList<Order.Open> x", "")]
    [InlineData("MJ303", "string Note", "Order.Open x", "to load 'x', or a [Load(Id = nameof(...))] or [Load<TSpecification>] on it")]
    [InlineData("MJ303", "OrderId A, OrderId B", "Order.Open x", "exactly one property of type 'OrderId'")]
    [InlineData("MJ118", "OrderId Id", "[Load] Order.Open x", "an aggregate is loaded without it")]
    [InlineData("MJ310", "string Note", "[Load<WithNote>(Version = \"Nope\")] Order.Open x", "")]
    [InlineData("MJ118", "OrderId Id, string Note", "[Load, Load<WithNote>] Order.Open x", "only once on a parameter")]
    [InlineData("MJ118", "OrderId Id, string Note", "[Load<WithNote>, Load] Order.Open x", "only once on a parameter")]
    // An empty list, or none, would never ask the policy.
    [InlineData("MJ311", "string Note", "[Load<WithNote>(Limit = 5)] IReadOnlyList<Order.Open> x", "", "MayPay")]
    [InlineData("MJ311", "string Note", "[Load<WithNote>] Order.Open? x", "", "MayPay")]
    public void Loading_by_a_specification_that_does_not_fit(string error, string input, string parameter, string why, string access = "Anyone")
    {
        var problems = GeneratorHarness.Run(Shop.Domain, Specs, Loading(input, parameter, access)).Problems;

        var problem = Assert.Single(problems, p => p.Id == error);
        Assert.Contains(why, problem.GetMessage());
        Assert.DoesNotContain(problems, p => p.Location.SourceTree?.FilePath.EndsWith(".g.cs", StringComparison.Ordinal) == true);
    }

    [Theory]
    [InlineData("string Note", "[Load<WithNote>] Order.Open x")]
    [InlineData("string Note", "[Load<WithNote>] Order x", "MayPay")]
    [InlineData("string Note", "[Load<WithNote>] Order.Open? x")]
    [InlineData("string Note, long? Seen", "[Load<WithNote>(Version = \"Seen\")] Order.Open x")]
    [InlineData("string Note", "[Load<WithNote>(Limit = 1)] IReadOnlyList<Order> x")]
    [InlineData("string Note", "[Load<WithNote>(Limit = 1)] Batch<Order.Paid> x")]
    // It may take less than there is, or be happy with nothing.
    [InlineData("OrderId Id", "[Load<AnyOf>] Order.Open x")]
    [InlineData("OrderId? Id, int Size", "[Load<AnyOf>] Order.Open x")]
    [InlineData("int Other", "[Load<Every>(Limit = 5)] IReadOnlyList<Order.Open> x")]
    [InlineData("int Other", "[Load<Mine>] Order.Open x")]
    [InlineData("OrderId Id", "Order.Open x, IRepository<Order> orders, IQueryable<OrderRow> rows", "MayPay")]
    [InlineData("OrderId? Id", "Order.Open? x")]
    [InlineData("OrderId From, OrderId To", "[Load(Id = \"From\")] Order.Open x, [Load(Id = \"To\")] Order.Paid y", "MayPay")]
    [InlineData("OrderId Id, string Note", "Order.Open x, [Load<WithNote>(Limit = 5)] IReadOnlyList<Order.Open> others", "MayPay")]
    public void Loading_by_a_specification_that_fits(string input, string parameter, string access = "Anyone") =>
        GeneratorHarness.Run(Shop.Domain, Specs, Loading(input, parameter, access)).AssertClean();

    [Fact]
    public void Two_aggregates_of_the_same_name_have_rows_of_their_own()
    {
        const string elsewhere = """
            namespace Host.Rows { public sealed class OrderRow : IRow { public string State => ""; public long Version => 1; } }
            namespace Shop { public sealed record Wrong(string Note) : ISpecification<Host.Rows.OrderRow> { public System.Linq.Expressions.Expression<Func<Host.Rows.OrderRow, bool>> Where => row => true; } }
            """;

        var problems = GeneratorHarness.Run(Shop.Domain, elsewhere, Loading("string Note", "[Load<Wrong>] Order.Open x")).Problems;

        Assert.Equal("MJ318", Assert.Single(problems).Id);
    }

    /// <summary>A class with two triggers is found twice, and a trigger in the wrong place is wrong in more than one way.</summary>
    [Theory]
    [InlineData("MJ309", "[Post<Anyone>(\"/x\"), Job] public static partial class Bad { public sealed record Request(int A); public sealed partial record Input; static int Handle(Request r) => 1; }")]
    [InlineData("MJ100", "[Post<Anyone>(\"/x\"), On<Went, Left>] public static class Bad { public sealed record Request(int A); static int Handle(Request r) => 1; }")]
    [InlineData("MJ309", "[On<Went, Left>] public static partial class Bad { static void Handle(Went went) { } }")]
    [InlineData("MJ320", "public static partial class Bad { [Post<Anyone>(\"/x\")] public sealed record Request(int A); static int Handle(Request r) => 1; }")]
    [InlineData("MJ320", "public static partial class Bad { public sealed record Request(int A); static int Handle(Request r) => 1; }")]
    [InlineData("MJ118", "public static partial class Bad { [On<Went>] static void Handle(Went went) { } }")]
    [InlineData("MJ320", "public static class Bad { static void Handle(Went went) { } }")]
    public void A_mistake_in_a_feature_is_said_once(string error, string code)
    {
        var problems = GeneratorHarness.Run(Shop.Domain, "namespace Shop; [Exposed] public sealed record Went(OrderId Id) : IDomainEvent; [Exposed] public sealed record Left(OrderId Id) : IDomainEvent; " + code).Problems;

        Assert.Equal(error, Assert.Single(problems).Id);
    }

    /// <summary>Its name alone makes nothing a handler of Majal.</summary>
    [Theory]
    [InlineData("public static class Mailing { public static void Handle(Went went) { } }")]
    [InlineData("public static class Errors { static string Handle(Exception exception) => exception.Message; public static string Of(Exception e) => Handle(e); }")]
    [InlineData("public sealed class Mailer { public void Handle(Went went) { } private static void Handle(int x) { } public void F() => Handle(1); }")]
    [InlineData("public static class Totals { static int Handle(Order.Open order) => order.Lines.Count; public static int Of(Order.Open order) => Handle(order); }")]
    public void Another_method_named_Handle_is_left_alone(string code) =>
        GeneratorHarness.Run(Shop.Domain, "namespace Shop; [Exposed] public sealed record Went(OrderId Id) : IDomainEvent; " + code).AssertClean();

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
    [InlineData("MJ400", "namespace Shopping; [Get<Anyone>(\"/x\")] public static partial class Bad { public sealed record Request; static int Handle(Request request) => 1; }")]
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
