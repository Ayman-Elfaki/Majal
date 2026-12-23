using Majal.Tests.Infrastructure;
using Microsoft.CodeAnalysis;

namespace Majal.Tests;

/// <summary>Entities, histories, scopes, services, finders, reactions, policies and module boundaries.</summary>
public sealed class BreadthTests
{
    /// <summary>A second aggregate for the shop, with everything that can hang on one.</summary>
    internal const string Cart = """
        namespace Shop;

        [Id] public readonly partial record struct CartId;
        [Id] public readonly partial record struct ItemId;
        [Id] public readonly partial record struct BranchId;

        [Entity]
        public sealed partial record Item(ItemId Id, Sku Sku, int Quantity, ValueList<string> Tags)
        {
            [Invariant] private Refused? InRange() => Quantity > 0 ? null : new Refused("quantity", "At least one.");
        }

        [Entity] public sealed partial record Visit(ItemId Id, DateTimeOffset At);

        public sealed record Address(string City, ValueList<string> Lines);

        [Aggregate, Auditable]
        public closed partial record Cart
        {
            public CartId Id { get; private init; }
            [ScopeKey] public BranchId? Branch { get; private init; }
            public Address Address { get; private init; }
            public EntityList<Item> Items { get; private init; }
            public AppendOnly<Visit> Visits { get; private init; }

            [Factory] public static Decision<Active> Start_(BranchId? branch, Address address) =>
                Start.Active(CartId.New(), branch, address, [], AppendOnly<Visit>.None).Raise(c => new CartStarted(c.Id, null));

            [Transition] public Decision<Cart> Look(ItemId id, DateTimeOffset at) => Stay(this with { Visits = Visits.Add(new Visit(id, at)) });
            [Invariant] private Refused? HasRoom() => Items.Count > 9 ? Refuse("full", "Full.") : null;
            [Invariant] private Refused? HasCity() => Address.City.Length > 0 ? null : Refuse("city", "No city.");

            [State("active"), Unique(nameof(Branch))]
            public sealed partial record Active : Cart
            {
                [Transition] public Decision<Active> Put(Item item) => Stay(this with { Items = Items.Put(item) });
                [Transition] public Decision<Dropped> Drop() => Become.Dropped();
            }

            [State("dropped", Hidden = true)] public sealed partial record Dropped : Cart;
        }

        public sealed record CartStarted(CartId Cart, OrderId? Order) : IDomainEvent;

        public sealed record CartIn(BranchId Branch) : ISpecification<CartRow>
        {
            public System.Linq.Expressions.Expression<Func<CartRow, bool>> Where => row => row.Branch == Branch;
        }

        public sealed record StaleCarts(DateTimeOffset Before, TimeProvider Clock) : ISpecification<CartRow>
        {
            public System.Linq.Expressions.Expression<Func<CartRow, bool>> Where => row => row.UpdatedAt < Before;
        }

        public interface IClockwork { int Tick(); }
        [Adapter<IClockwork>(Singleton = true)] public sealed class Clockwork : IClockwork { public int Tick() => 1; }
        [DomainService] public sealed class Prices(IClockwork clockwork, TimeProvider clock, IRepository<Cart, CartId, CartRow> carts, IRepository<Order, OrderId> orders) { public object[] Of() => [clockwork, clock, carts, orders]; }
        [Service] public sealed class Mailer(Prices prices, IServiceProvider services) { public object[] Of() => [prices, services]; }

        public sealed class OwnsCart : IPolicy<Cart> { public bool Allows(System.Security.Claims.ClaimsPrincipal user, Cart cart) => true; }

        [Feature]
        public static partial class DropCart
        {
            [Post("/carts/{id}/drop"), Authorize<OwnsCart>] public sealed record Request(CartId Id);
            [Handle] private static Decision<Cart.Dropped> Handle(Request request, [Load] Cart.Active cart) => cart.Drop();
        }

        [Feature]
        public static partial class FillCart
        {
            [Post("/carts/fill"), Authorize<OwnsCart>] public sealed record Request(BranchId Branch, DateTimeOffset Before, long? Version);
            [Handle] private static Decision<Cart.Dropped> Handle(Request request, [Load<CartIn>(Version = "Version")] Cart.Active cart, [Load<CartIn>] Cart.Dropped? dropped, [Load<StaleCarts>(Limit = 10)] IReadOnlyList<Cart> stale, [Load<StaleCarts>(Limit = 5)] Batch<Cart.Active> some) => cart.Drop();
        }

        [Feature]
        public static partial class CheckOrder
        {
            [Reacts<CartStarted>]
            private static async Task<Decision<Order.Open>?> Handle(CartStarted started, [Load] Order.Open? order, Mailer mailer) { await Task.Yield(); return null; }
        }

        [Feature]
        public static partial class CountCarts
        {
            [Get("/carts"), Public] public sealed record Request(string? Search);
            [Handle] private static Answer<string> Handle(Request request) => request.Search is null ? new Invalid("search", "missing", "Search for something.") : "1";
        }
        """;

    [Fact]
    public void Everything_an_aggregate_can_have_matches_its_snapshot()
    {
        var result = GeneratorHarness.Run(Shop.Domain, Cart);

        result.AssertClean();
        Snapshot.Match(result);
    }

    private const string Bad = "[Aggregate] public sealed partial record Bad { public OrderId Id { get; private init; } ";

    [Theory]
    // Entities
    [InlineData("MJ100", "[Entity] public sealed record E(ItemId Id);")]
    [InlineData("MJ120", "[Entity] public partial record E(ItemId Id);")]
    [InlineData("MJ120", "[Entity] public sealed partial record E(int Id);")]
    [InlineData("MJ120", "[Entity] public sealed partial record E(ItemId? Id);")]
    [InlineData("MJ120", "[Entity] public sealed partial record E(string Name);")]
    [InlineData("MJ120", "[Entity] public sealed partial record E(ItemId Id) { public int Size { get; init; } }")]
    [InlineData("MJ120", "[Entity] public sealed partial record E(ItemId Id, EntityList<Item> Items);")]
    [InlineData("MJ120", "public static partial class Outer { [Entity] public sealed partial record E(ItemId Id); }")]
    [InlineData("MJ109", "[Entity] public sealed partial record E(ItemId Id, int Position);")]
    [InlineData("MJ110", "[Entity] public sealed partial record E(ItemId Id, List<int> Sizes);")]
    [InlineData("MJ121", Bad + "public EntityList<Item>? Items { get; private init; } }")]
    [InlineData("MJ121", Bad + "public EntityList<Item> Items { get; private init; } } public sealed record Item(int X);", "Items are no entities")]
    [InlineData("MJ121", "[Aggregate] public closed partial record Bad { public OrderId Id { get; private init; } [State(\"a\")] public sealed partial record A : Bad { public AppendOnly<E> Log { get; private init; } } } [Entity] public sealed partial record E(ItemId Id);")]
    [InlineData("MJ122", Bad + "public EntityList<Item> Items { get; private init; } }")]
    [InlineData("MJ122", Bad + "public EntityList<E> A { get; private init; } public AppendOnly<E> B { get; private init; } } [Entity] public sealed partial record E(ItemId Id);")]
    [InlineData("MJ116", "public static class Probe { static void F(Microsoft.EntityFrameworkCore.DbSet<ItemRow> rows, ItemRow row) => rows.Remove(row); }")]
    [InlineData("CS0272", "public static class Probe { static void F(ItemRow row) => row.Quantity = 3; }")]
    // Values
    [InlineData("MJ110", Bad + "public Node Node { get; private init; } } public sealed record Node(ValueList<Node> Children);")]
    [InlineData("MJ110", Bad + "public Deep Deep { get; private init; } } public sealed record Deep(Inner Inner); public sealed record Inner(object X);")]
    [InlineData("MJ110", Bad + "public ValueList<ValueList<int>> Grid { get; private init; } }")]
    [InlineData("MJ110", Bad + "public Deep Deep { get; private init; } } public sealed record Deep(ValueList<string?> Names);")]
    // Scopes, audit
    [InlineData("MJ128", Bad + "[ScopeKey] public string Branch { get; private init; } }")]
    [InlineData("MJ128", "[Aggregate] public closed partial record Bad { public OrderId Id { get; private init; } [State(\"a\")] public sealed partial record A : Bad { [ScopeKey] public BranchId Branch { get; private init; } } }")]
    [InlineData("MJ118", "[Auditable] public sealed record NotOne(int X);")]
    // Unique
    [InlineData("MJ118", "[Unique(\"X\")] public sealed record NotOne(int X);")]
    [InlineData("MJ129", "[Unique(\"Nmae\")] " + Bad + "public string Name { get; private init; } }", "no stored property 'Nmae'")]
    [InlineData("MJ129", "[Unique(\"Name\")] " + Bad + "public string Name => \"computed\"; }", "no stored property 'Name'")]
    [InlineData("MJ129", "[Unique(\"Id\")] " + Bad + "}", "unique by itself")]
    [InlineData("MJ129", "[Unique(\"Name\", \"Name\")] " + Bad + "public string Name { get; private init; } }", "twice")]
    [InlineData("MJ129", "[Unique(\"Address\")] " + Bad + "public Address Address { get; private init; } }", "not a single value")]
    [InlineData("MJ129", "[Unique(\"Names\")] " + Bad + "public ValueList<string> Names { get; private init; } }", "not a single value")]
    [InlineData("MJ129", "[Aggregate, Unique(\"Name\")] public closed partial record Bad { public OrderId Id { get; private init; } [State(\"a\")] public sealed partial record A : Bad { public string Name { get; private init; } } }", "'Bad' has no stored property 'Name'")]
    [InlineData("MJ109", "[Aggregate, Auditable] public sealed partial record Bad { public OrderId Id { get; private init; } public DateTimeOffset CreatedAt { get; private init; } }")]
    // Events
    [InlineData("MJ123", "public sealed record Lonely(OrderId Id) : IDomainEvent;")]
    [InlineData("MJ309", "[Feature] public static partial class F { [Reacts<CartStarted>, On<CartStarted>] static void Handle(CartStarted e) { } }")]
    [InlineData("MJ118", "public static class Loose { [Reacts<CartStarted>] public static void Handle(CartStarted e) { } }")]
    // Services
    [InlineData("MJ124", "[DomainService] public sealed class S(Mailer mailer) { public object Of() => mailer; }")]
    [InlineData("MJ124", "[DomainService] public sealed class S(IServiceProvider services) { public object Of() => services; }")]
    [InlineData("MJ125", "[Service] public abstract class S;")]
    [InlineData("MJ125", "[Service] public sealed class S<T>;")]
    [InlineData("MJ125", "public static class Outer { [Service] private sealed class S; }")]
    [InlineData("MJ125", "[Adapter<IClockwork>] public sealed class S;")]
    [InlineData("MJ127", "[Adapter<IClockwork>] public sealed class S : IClockwork { public int Tick() => 2; }")]
    // Policies
    [InlineData("MJ311", "[Feature] public static partial class F { [Post(\"/f\"), Authorize<OwnsCart>] public sealed record Request(OrderId Id); [Handle] static Decision<Order> Handle(Request r, [Load] Order order) => new Refused(\"no\", \"No.\"); }")]
    [InlineData("MJ311", "[Feature] public static partial class F { [Post(\"/f\"), Authorize<OwnsCart>] public sealed record Request(CartId? Id); [Handle] static Decision<Cart>? Handle(Request r, [Load] Cart? cart) => null; }")]
    [InlineData("MJ308", "[Feature] public static partial class F { [Post(\"/f\"), Authorize<OwnsCart>, Public] public sealed record Request(CartId Id); [Handle] static Decision<Cart> Handle(Request r, [Load] Cart cart) => new Refused(\"no\", \"No.\"); }")]
    [InlineData("MJ313", "public sealed class P : IPolicy<Cart.Active> { public bool Allows(System.Security.Claims.ClaimsPrincipal user, Cart.Active cart) => true; }")]
    [InlineData("MJ115", "public static class Probe { static int F(Answer<string> answer) => answer switch { string => 1, Refused => 2 }; }")]
    [InlineData("MJ312", "[Module(\"shop2\")] public sealed partial class Unused; public static class X; } namespace Shop.More { using Shop; [Feature] public static partial class DropCart { [Post(\"/more\"), Public] public sealed record Request(int X); [Handle] static int Handle(Request r) => 1; }", "blocks")]
    public void Declaring_something_wrongly(string error, string code, string? note = null)
    {
        code = note == "blocks" ? $"namespace Shop.Deeper {{ {code} }}" : $"namespace Shop; {code}";
        var cart = note == "Items are no entities" ? Cart.Replace("record Item(", "record Thing(").Replace("<Item>", "<Thing>").Replace("(Item item)", "(Thing item)") : Cart;
        var problems = GeneratorHarness.Run(Shop.Domain, cart, code).Problems;

        var generated = problems.Where(p => p.Id.StartsWith("CS", StringComparison.Ordinal) && p.Location.SourceTree?.FilePath.EndsWith(".g.cs", StringComparison.Ordinal) == true).ToList();
        Assert.True(generated.Count == 0, $"Errors in generated code:{Environment.NewLine}{string.Join(Environment.NewLine, generated)}");
        Assert.True(problems.Any(p => p.Id == error), $"Expected {error}, got:{Environment.NewLine}{string.Join(Environment.NewLine, problems)}");
    }

    [Theory]
    [InlineData("[Entity] public sealed partial record E(ItemId Id, Address? Address, string? Row, DateTimeOffset At = default);")]
    [InlineData("[Aggregate] public closed partial record Good { public OrderId Id { get; private init; } [State(\"a\")] public sealed partial record A : Good { public EntityList<E> Items { get; private init; } } [State(\"b\")] public sealed partial record B : Good { public EntityList<E> Items { get; private init; } } [State(\"c\")] public sealed partial record C : Good; } [Entity] public sealed partial record E(ItemId Id);")]
    [InlineData("[Aggregate] public sealed partial record Good { public OrderId Id { get; private init; } public ValueList<Address> Addresses { get; private init; } public NonEmptyList<Pair>? Pairs { get; private init; } } public sealed record Pair(Address A, NonEmptyList<DateOnly> Days);")]
    [InlineData("[Aggregate] public sealed partial record Good { public OrderId Id { get; private init; } public Outer X { get; private init; } public Texts Y { get; private init; } } public sealed record Outer(Line Line); public sealed record Texts(ValueList<string> All);")]
    [InlineData("[Exposed] public sealed record Lonely(OrderId Id) : IDomainEvent;")]
    [InlineData("public abstract record Base(OrderId Id) : IDomainEvent;")]
    [InlineData("[DomainService] public sealed class S(Prices prices) { public object Of() => prices.Of(); }")]
    [InlineData("public interface IOther { } [Adapter<IOther>, Adapter<IDisposable>] public sealed class S : IOther, IDisposable { public void Dispose() { } }")]
    [InlineData("[Feature] public static partial class F { [Post(\"/f\"), Authorize<OwnsCart>, Authorize<Anyone>] public sealed record Request(CartId Id, CartId? Other); [Handle] static Decision<Cart> Handle(Request r, [Load(Id = \"Id\")] Cart cart, [Load(Id = \"Other\")] Cart? other) => new Refused(\"no\", \"No.\"); }")]
    [InlineData("[Feature] public static partial class F { [Reacts<CartStarted>] static Refused? Handle(CartStarted e) => null; } [Feature] public static partial class G { [On<CartStarted>] static ValueTask<Refused?> Handle(CartStarted e) => default; }")]
    [InlineData("public static class Probe { static int F(Answer<string> answer) => answer switch { string => 1, Refused => 2, Invalid => 3, null => 4 }; }")]
    public void Near_misses_are_fine(string code) => GeneratorHarness.Run(Shop.Domain, Cart, "namespace Shop; " + code).AssertClean();

    [Fact]
    public void An_id_of_another_entity_finds_nothing_to_compile_with()
    {
        var problems = GeneratorHarness.Run(Shop.Domain, Cart, "namespace Shop; public static class Probe { static object? F(Cart cart, OrderId id) => cart.Items.Find(id); }").Problems;

        Assert.StartsWith("CS", Assert.Single(problems).Id);
    }

    [Fact]
    public void A_policy_without_its_aggregate_lets_nobody_in()
    {
        var result = GeneratorHarness.Run(Shop.Domain, Cart, "namespace Shop; [Feature] public static partial class F { [Post(\"/f\"), Authorize<OwnsCart>] public sealed record Request(CartId Id); [Handle] static int Handle(Request r) => 1; }");

        Assert.Contains("Allows(global::Majal.SliceContext context) => false;", result.GeneratedTrees.Single(t => t.FilePath.EndsWith("Shop.F.Slice.g.cs")).ToString());
    }

    private const string Stock = """
        namespace Stock;
        [Module("stock")] public sealed partial class StockModule;
        [Id, Exposed] public readonly partial record struct BinId;
        [Id] public readonly partial record struct ShelfId;
        [Exposed] public static class Finder { public static int Count => 1; public sealed class Options; }
        public static class Hidden { public static int Count => 1; public static int Twice(this int x) => x * 2; }
        public sealed record OnShelf(ShelfId Shelf) : ISpecification<BinRow> { public System.Linq.Expressions.Expression<Func<BinRow, bool>> Where => row => true; }
        [Aggregate] public sealed partial record Bin { public BinId Id { get; private init; } }
        """;

    private const string Uses = "namespace Sales; [Module(\"sales\"), DependsOn<Stock.StockModule>] public sealed partial class SalesModule; ";

    [Theory]
    [InlineData("MJ404", Uses + "public static class Probe { public static int F() => Stock.Hidden.Count; }")]
    [InlineData("MJ404", Uses + "public static class Probe { public static object F(Stock.BinRow row) => row; }")]
    [InlineData("MJ404", "using Stock; " + Uses + "public static class Probe { public static int F() => 3.Twice(); }")]
    [InlineData("MJ404", "using static Stock.Hidden; " + Uses + "public static class Probe { public static int F() => Count; }")]
    [InlineData("MJ404", Uses + "public sealed record Probe(IRepository<Stock.Bin, Stock.BinId> Bins);")]
    [InlineData("MJ404", Uses + "public static class Probe { public static object F() => typeof(LoadAttribute<Stock.OnShelf>); }")]
    [InlineData("MJ404", Uses + "[Feature] public static partial class F { [Get(\"/f\"), Public] public sealed record Request(Stock.ShelfId Shelf); [Handle] static int Handle(Request r, [Load<Stock.OnShelf>] Stock.Bin bin) => 1; }")]
    [InlineData("MJ404", Uses + "public static class Probe { static int F([Load<Stock.OnShelf>] int x) => x; }")]
    [InlineData("MJ403", "namespace Sales; [Module(\"sales\")] public sealed partial class SalesModule; public sealed record Probe(Stock.BinId Bin);")]
    [InlineData("MJ405", "namespace A; [Module(\"a\"), DependsOn<B.BModule>] public sealed partial class AModule; } namespace B { [Module(\"b\"), DependsOn<A.AModule>] public sealed partial class BModule;", "blocks")]
    [InlineData("MJ405", "namespace A; [Module(\"a\"), DependsOn<AModule>] public sealed partial class AModule;")]
    public void Crossing_a_module_boundary(string error, string code, string? note = null)
    {
        if (note == "blocks") code = code.Replace("namespace A;", "namespace A {") + " }";
        var problems = GeneratorHarness.Run(Stock, code).Problems;

        Assert.True(problems.Any(p => p.Id == error), $"Expected {error}, got:{Environment.NewLine}{string.Join(Environment.NewLine, problems)}");
        Assert.DoesNotContain(problems, p => p.Id.StartsWith("CS", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(Uses + "public static class Probe { public static object F(Stock.BinId? bin) => new Stock.Finder.Options() ?? (object)Stock.Finder.Count; }")]
    [InlineData("namespace Host; public static class Probe { public static int F(Stock.BinRow row) => Stock.Hidden.Count; }")]
    [InlineData("namespace Stock.Inner; public static class Probe { public static int F() => Hidden.Count; }")]
    [InlineData("using Stock; " + Uses + "public static class Probe { public static int Hidden => 1; public static int F(Host.Shared shared) => Probe.Hidden; } } namespace Host { public sealed class Shared;", "blocks")]
    public void Staying_inside_a_module_is_fine(string code, string? note = null)
    {
        if (note == "blocks") code = code.Replace("namespace Sales;", "namespace Sales {") + " }";
        GeneratorHarness.Run(Stock, code).AssertClean();
    }

    [Fact]
    public void A_boundary_holds_between_assemblies_too()
    {
        var stock = GeneratorHarness.Run(Stock);
        stock.AssertClean();

        var problems = GeneratorHarness.Run([stock.Output.ToMetadataReference()], Uses + "public static class Probe { public static int F() => Stock.Hidden.Count + Stock.Finder.Count; }").Problems;

        Assert.Equal("MJ404", Assert.Single(problems).Id);
    }

    [Fact]
    public void A_specification_of_another_assembly_loads_too()
    {
        var domain = GeneratorHarness.Run(Shop.Domain, Cart);
        domain.AssertClean();

        // The row is there by now, so it is compared by its full name.
        var result = GeneratorHarness.Run([domain.Output.ToMetadataReference()],
            "namespace Host; using Shop; [Feature] public static partial class Peek { [Get(\"/peek\"), Public] public sealed record Request(BranchId Branch); [Handle] static int Handle(Request r, [Load<CartIn>] Cart.Active cart) => 1; }");

        // A host has no module, which is all that is wrong with it.
        Assert.Equal("MJ400", Assert.Single(result.Problems).Id);
        Assert.Contains("new global::Shop.CartIn(Branch: input.Branch)", Assert.Single(result.GeneratedTrees).ToString());
    }

    [Fact]
    public void A_missing_dependency_is_reported_where_it_is_used()
    {
        var problems = GeneratorHarness.Run(Stock, "namespace Sales; [Module(\"sales\")] public sealed partial class SalesModule; public static class Probe { public static int F() => Stock.Finder.Count; }").Problems;

        Assert.Equal("Module 'SalesModule' uses 'Finder' of module 'StockModule'; add [DependsOn<StockModule>] to it", Assert.Single(problems).GetMessage());
    }
}
