using Majal.Tests.Infrastructure;
using Microsoft.CodeAnalysis;

namespace Majal.Tests;

public sealed class GeneratorTests
{
    [Fact]
    public void Generated_code_compiles_without_warnings_and_matches_its_snapshot()
    {
        var result = GeneratorHarness.Run(Shop.Domain, Shop.PayOrder);

        result.AssertClean();
        Snapshot.Match(result);
    }

    /// <summary>What a record of another project has by default is known only as a value, not as source.</summary>
    [Fact]
    public void A_request_with_a_record_of_another_assembly_keeps_its_defaults()
    {
        using var image = new MemoryStream();
        Assert.True(GeneratorHarness.Compile("""
            namespace Common;
            public sealed record Window(string Name, int Size = 20, decimal Rate = -1.5m, DayOfWeek Day = DayOfWeek.Friday, string Text = "a\"b", char Mark = '\'', long Far = 5000000000, bool IsOpen = true, Guid At = default, string? Note = null);
            """).Emit(image, cancellationToken: TestContext.Current.CancellationToken).Success);
        var result = GeneratorHarness.Run([Microsoft.CodeAnalysis.MetadataReference.CreateFromImage(image.ToArray())], Shop.Domain, """
            namespace Shop;
            [Post<Anyone>("/x")] public static partial class Look { public sealed record Request(Common.Window Window); [Handle] static string Handle(Request request) => request.Window.Text; }
            """);

        result.AssertClean();
        var slice = result.GeneratedTrees.Single(t => t.FilePath.EndsWith("Shop.Look.Slice.g.cs", StringComparison.Ordinal)).ToString();
        foreach (var value in new[] { "(int)(20)", "(decimal)(-1.5m)", "(global::System.DayOfWeek)(5)", "(string)(\"a\\\"b\")", "(char)('\\'')", "(long)(5000000000)", "(bool)(true)" })
            Assert.Contains($".Value : {value}", slice);
        Assert.Equal(1, slice.Split("required: true").Length - 1 - 1);
    }

    [Fact]
    public void A_request_for_a_page_matches_its_snapshot()
    {
        var result = GeneratorHarness.Run(Shop.Domain, """
            namespace Shop;
            [Get<Anyone>("/customers/{city}/orders")] public static partial class ListOrders
            {
                public sealed record Request(string City, OrderId? From = null) : PageRequest(Size: 50);
                [Handle] static Page<string> Handle(Request request) => new([], request.After, request.Before);
            }
            [Get<Anyone>("/orders")] public static partial class ListAll
            {
                public sealed record Request : PageRequest;
                [Handle] static int Handle(Request request) => request.Size;
            }
            """);

        result.AssertClean();
        Snapshot.Match(result);
    }

    [Theory]
    [InlineData("[Aggregate] public sealed partial record Note { public NoteId Id { get; private init; } }")]
    [InlineData("[Aggregate] public sealed partial record Note { public NoteId Id { get; private init; } public string @class { get; private init; } public int? Count { get; private init; } public DayOfWeek Day { get; private init; } }")]
    [InlineData("[Aggregate] public sealed partial record Note { public NoteId Id { get; private init; } public ValueList<string> Tags { get; private init; } public ValueList<NoteId>? Links { get; private init; } }")]
    [InlineData("""
        [Aggregate] public closed partial record Note
        {
            public NoteId Id { get; private init; }
            [State("draft")] public sealed partial record Draft : Note { public string? Text { get; private init; } }
            [State("sent")] public sealed partial record Sent : Note { public string Text { get; private init; } public int Count { get; private init; } }
            [State("gone")] public sealed partial record Gone : Note;
        }
        """)]
    public void Aggregates_of_every_shape_compile(string aggregate) =>
        GeneratorHarness.Run("namespace Shop; [Module(\"shop\")] public sealed partial class ShopModule; [Id] public readonly partial record struct NoteId; " + aggregate).AssertClean();

    [Theory]
    [InlineData("Get<Anyone>(\"/x\")", "public sealed record Request; [Handle] static int Handle(Request request) => 1;")]
    [InlineData("Get<Anyone>(\"/x\")", "public sealed record Request(int Page = 1, string? Search = null); [Handle] static Task<string?> Handle(Request request, CancellationToken ct) => Task.FromResult<string?>(null);")]
    [InlineData("Delete<Anyone>(\"/x\")", "public sealed record Request(Sku Sku); [Handle] static void Handle(Request request) { }")]
    [InlineData("Put<Anyone>(\"/x\")", "public sealed record Request(ValueList<Line> Lines, Line? One); [Handle] static Task Handle(Request request, IQueryable<OrderRow> orders) => Task.CompletedTask;")]
    [InlineData("Post<Anyone>(\"/x\")", "public sealed record Request(NonEmptyList<Line> Lines); [Handle] static async Task<Decision<Order.Open>> Handle(Request request) { await Task.Yield(); return Order.Place(request.Lines); }")]
    [InlineData("Post<Anyone>(\"/x\")", "public sealed record Request(OrderId Id); [Handle] static Decision<Order> Handle(Request request, [Load] Order order) => order switch { Order.Open open => open.Add(new Line(Sku.Create(\"a\"), 1)).Then(o => (Decision<Order>)new Refused(\"no\", \"No.\")), Order.Paid => new Refused(\"paid\", \"Paid.\") };")]
    [InlineData("On<Probe.Happened>", "public sealed record Happened(OrderId Id) : IDomainEvent; [Handle] static void Handle(Happened happened) { }")]
    public void Features_of_every_shape_compile(string trigger, string members) =>
        GeneratorHarness.Run(Shop.Domain, $"namespace Shop; [{trigger}] public static partial class Probe {{ {members} }}").AssertClean();

    [Fact]
    public void Error_codes_follow_the_stored_state_name_not_the_type_name()
    {
        var result = GeneratorHarness.Run(Shop.Domain.Replace("[State(\"open\")]", "[State(\"pending\")]"), Shop.PayOrder);

        Assert.Contains("\"order\", \"pending\", null, cancellationToken", result.GeneratedTrees.Single(t => t.FilePath.EndsWith("PayOrder.Slice.g.cs")).ToString());
    }

    [Fact]
    public void An_endpoint_that_does_not_say_who_may_use_it_does_not_exist()
    {
        var result = GeneratorHarness.Run(Shop.Domain, Shop.PayOrder.Replace("Post<Somebody>", "Post"));

        Assert.All(result.Problems, p => Assert.Equal("CS0305", p.Id));
        Assert.DoesNotContain(result.GeneratedTrees, t => t.FilePath.EndsWith("PayOrder.Slice.g.cs"));
    }

    /// <summary>The name alone opens nothing.</summary>
    [Fact]
    public void A_policy_of_the_application_that_is_named_Anyone_is_asked()
    {
        var result = GeneratorHarness.Run(Shop.Domain.Replace("class Somebody", "class Anyone"), Shop.PayOrder.Replace("Somebody", "Anyone"));

        result.AssertClean();
        Assert.Contains("context.Allows<global::Shop.Anyone>()", result.GeneratedTrees.Single(t => t.FilePath.EndsWith("PayOrder.Slice.g.cs")).ToString());
    }

    [Fact]
    public void Moving_a_declaration_renders_nothing_again()
    {
        var compilation = GeneratorHarness.Compile(Shop.Domain);
        var driver = GeneratorHarness.CreateDriver().RunGenerators(compilation, TestContext.Current.CancellationToken);

        var moved = GeneratorHarness.Compile("\n\n" + Shop.Domain);
        driver = driver.RunGenerators(compilation.ReplaceSyntaxTree(compilation.SyntaxTrees[0], moved.SyntaxTrees[0]), TestContext.Current.CancellationToken);

        var outputs = driver.GetRunResult().Results.SelectMany(r => r.TrackedOutputSteps).SelectMany(s => s.Value).SelectMany(s => s.Outputs);
        Assert.All(outputs, o => Assert.Equal(IncrementalStepRunReason.Cached, o.Reason));
    }

    [Fact]
    public void Editing_one_aggregate_reads_only_that_one_again()
    {
        const string first = "namespace Shop; [Id] public readonly partial record struct AId; [Aggregate] public sealed partial record A { public AId Id { get; private init; } }";
        const string second = "namespace Shop; [Id] public readonly partial record struct BId; [Aggregate] public sealed partial record B { public BId Id { get; private init; } }";
        var compilation = GeneratorHarness.Compile(first, second);
        var driver = GeneratorHarness.CreateDriver().RunGenerators(compilation, TestContext.Current.CancellationToken);

        var edited = GeneratorHarness.Compile(first, second.Replace("public BId Id", "public int Size { get; private init; } public BId Id"));
        driver = driver.RunGenerators(compilation.ReplaceSyntaxTree(compilation.SyntaxTrees[1], edited.SyntaxTrees[1]), TestContext.Current.CancellationToken);

        var outputs = driver.GetRunResult().Results[0].TrackedOutputSteps.SelectMany(s => s.Value).SelectMany(s => s.Outputs).Select(o => o.Reason).ToList();
        Assert.Contains(IncrementalStepRunReason.Modified, outputs);
        Assert.Contains(IncrementalStepRunReason.Cached, outputs);
    }

    /// <summary>There is one feature of each kind, and each is read under an attribute of its own.</summary>
    [Fact]
    public void Editing_one_feature_writes_only_that_one_again()
    {
        const string wentAway = "public sealed record Went(OrderId Id) : IDomainEvent; ";
        string[] features =
        [
            "[Get<Anyone>(\"/a\")] public static partial class A { public sealed record Request(int X); [Handle] static int Handle(Request r) => 1; }",
            "[Post<Somebody>(\"/b\")] public static partial class B { public sealed record Request(int X); [Handle] static int Handle(Request r) => 1; }",
            "[Job] public static partial class C { public sealed partial record Input(int X); [Handle] static void Handle(Input i) { } }",
            wentAway + "[On<Went>] public static partial class D { [Handle] static void Handle(Went went) { } }",
            "[Reacts<Went>] public static partial class E { [Handle] static void Handle(Went went) { } }",
        ];
        var sources = features.Select(f => "namespace Shop; " + f).Prepend(Shop.Domain).ToArray();
        var compilation = GeneratorHarness.Compile(sources);
        var driver = GeneratorHarness.CreateDriver().RunGenerators(compilation, TestContext.Current.CancellationToken);

        for (var i = 1; i < sources.Length; i++)
        {
            var edited = GeneratorHarness.Compile(sources[i].Replace("static void Handle(", "static Refused? Handle(").Replace("{ } }", "=> null; }").Replace("static int Handle(", "static string Handle(").Replace("=> 1;", "=> \"1\";")).SyntaxTrees[0];
            var reasons = driver.RunGenerators(compilation.ReplaceSyntaxTree(compilation.SyntaxTrees[i], edited), TestContext.Current.CancellationToken).GetRunResult()
                .Results.SelectMany(r => r.TrackedOutputSteps).SelectMany(s => s.Value).SelectMany(s => s.Outputs).Select(o => o.Reason).ToList();
            Assert.Single(reasons, r => r != IncrementalStepRunReason.Cached);
        }
    }

    [Fact]
    public void A_specification_is_read_again_only_where_it_loads_something()
    {
        const string specification = "namespace Shop; public sealed record Seen(long Version) : ISpecification<OrderRow> { public System.Linq.Expressions.Expression<Func<OrderRow, bool>> Where => row => row.Version == Version; }";
        const string feature = "namespace Shop; [Get<Anyone>(\"/find\")] public static partial class Find { public sealed record Request(long Version, OrderId Id); [Handle] static int Handle(Request r, [Load<Seen>] Order.Open x) => 1; }";
        var compilation = GeneratorHarness.Compile(Shop.Domain, Shop.PayOrder, feature, specification);
        var driver = GeneratorHarness.CreateDriver().RunGenerators(compilation, TestContext.Current.CancellationToken);

        // What it compares is nothing to the generator, but what it takes is.
        Assert.Equal(0, WrittenAfter(specification.Replace("==", ">")));
        Assert.Equal(1, WrittenAfter(specification.Replace("Seen(long Version)", "Seen(long Version, OrderId Id)")));

        int WrittenAfter(string edit)
        {
            var edited = GeneratorHarness.Compile(Shop.Domain, Shop.PayOrder, feature, edit).SyntaxTrees[3];
            return driver.RunGenerators(compilation.ReplaceSyntaxTree(compilation.SyntaxTrees[3], edited), TestContext.Current.CancellationToken).GetRunResult()
                .Results.SelectMany(r => r.TrackedOutputSteps).SelectMany(s => s.Value).SelectMany(s => s.Outputs).Count(o => o.Reason != IncrementalStepRunReason.Cached);
        }
    }

    /// <summary>What documentation says; at run time the aggregate itself says whether it is new.</summary>
    [Theory]
    [InlineData("Request r", "Order.Place([])", true, true)]
    [InlineData("Request r, [Load] Note note", "Order.Place([])", true, true)]
    [InlineData("Request r, [Load<All>] Order.Paid? order", "Order.Place([])", true, false)]
    [InlineData("Request r, [Load<All>(Limit = 5)] IReadOnlyList<Order.Paid> orders", "Order.Place([])", true, false)]
    [InlineData("Request r, IRepository<Order> orders", "Order.Place([])", true, false)]
    [InlineData("Request r, IRepository<Note> notes", "Order.Place([])", true, true)]
    [InlineData("Request r, [Load] Order.Open order", "Order.Place([])", true, false)]
    [InlineData("Request r, [Load] Order.Open order", "Shop.Order.Place([])", true, false)]
    [InlineData("Request r, [Load] Order.Open order", "order", false, false)]
    [InlineData("Request r, [Load] Order.Open order", "New()", true, false)]
    [InlineData("Request r, Orders orders", "Order.Place([])", true, false)]
    [InlineData("Request r, Notes notes, TimeProvider clock", "Order.Place([])", true, true)]
    public void Documentation_says_when_an_answer_can_be_a_new_aggregate(string parameters, string body, bool mayCreate, bool onlyCreates)
    {
        const string more = """
            namespace Shop;
            [Id] public readonly partial record struct NoteId;
            [Aggregate] public sealed partial record Note { public NoteId Id { get; private init; } }
            public sealed record All : ISpecification<OrderRow> { public System.Linq.Expressions.Expression<Func<OrderRow, bool>> Where => row => true; }
            public sealed class Orders { public Task<IReadOnlyList<Order.Paid?>> PaidAsync() => throw new NotSupportedException(); }
            public sealed class Notes { public Task<Note?> FindAsync() => throw new NotSupportedException(); public OrderId Last() => throw new NotSupportedException(); }
            """;

        var slice = GeneratorHarness.Run(Shop.Domain, more, $"namespace Shop; [Post<Anyone>(\"/make\")] public static partial class Make {{ public sealed record Request(OrderId Id, NoteId Note); [Handle] static Decision<Order.Open> Handle({parameters}) => {body}; {(body == "New()" ? "static Decision<Order.Open> New() => Order.Place([]);" : "")} }}")
            .GeneratedTrees.Single(t => t.FilePath.EndsWith("Shop.Make.Slice.g.cs")).ToString();

        Assert.Equal(mayCreate, slice.Contains("CreatedType => typeof(global::Majal.CreatedId<global::Shop.OrderId>)"));
        Assert.Equal(onlyCreates, slice.Contains("OnlyCreates => true"));
    }

    /// <summary>Rules about the same properties are one, wherever they stand.</summary>
    [Theory]
    [InlineData("", "Unique(nameof(Name))", "", "", """(["Name"], ["a"])""")]
    [InlineData("", "Unique(nameof(Name), nameof(Size))", "Unique(nameof(Size), nameof(Name))", "", """(["Name", "Size"], ["a", "b"])""")]
    [InlineData("[Unique(nameof(Thing.Name))]", "", "", "", """(["Name"], ["a", "b"])""")]
    [InlineData("[Unique(nameof(Thing.Name))]", "Unique(nameof(Name))", "", "Unique(nameof(Name))", """(["Name"], [])""")]
    [InlineData("", "Unique(nameof(Name)), Unique(nameof(Own))", "", "", """(["Name"], ["a"]);(["Own"], ["a"])""")]
    public void What_is_unique_holds_in_the_states_that_say_so(string aggregate, string a, string b, string hidden, string expected)
    {
        static string With(string attribute) => attribute.Length > 0 ? ", " + attribute : "";
        var source = $$"""
            namespace Shop;
            [Id] public readonly partial record struct ThingId;
            [Aggregate] {{aggregate}}
            public closed partial record Thing
            {
                public ThingId Id { get; private init; }
                public string Name { get; private init; }
                public int? Size { get; private init; }
                [State("a"){{With(a)}}] public sealed partial record A : Thing { public string Own { get; private init; } }
                [State("b"){{With(b)}}] public sealed partial record B : Thing;
                [State("c", Hidden = true){{With(hidden)}}] public sealed partial record C : Thing;
            }
            """;

        var result = GeneratorHarness.Run(Shop.Domain, source);

        result.AssertClean();
        var lines = result.GeneratedTrees.Single(t => t.FilePath.EndsWith("Shop.Thing.Aggregate.g.cs")).ToString().Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("shape.Unique"));
        Assert.Equal(expected, string.Join(";", lines.Select(l => l["shape.Unique".Length..].TrimEnd(';'))));
    }
}
