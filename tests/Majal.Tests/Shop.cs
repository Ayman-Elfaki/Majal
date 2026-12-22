namespace Majal.Tests;

/// <summary>A small domain that the generator tests build on.</summary>
internal static class Shop
{
    public const string Domain = """
        namespace Shop;

        [Module("shop")] public sealed partial class ShopModule;

        [Id] public readonly partial record struct OrderId;
        [Id] public readonly partial record struct PaymentId;

        [ValueObject<string>]
        public sealed partial record Sku
        {
            [Normalize] private static string Clean(string value) => value.Trim();
            [Rule] private static Refused? NotEmpty(string value) => value.Length > 0 ? null : new Refused("sku_empty", "Empty.");
        }

        public sealed record Line(Sku Sku, int Quantity);

        [Aggregate]
        public closed partial record Order
        {
            public OrderId Id { get; private init; }
            public Sku? Voucher { get; private init; }

            [Factory] public static Decision<Open> Place(NonEmptyList<Line> lines) => Start.Open(OrderId.New(), null, lines);

            [State("open")]
            public sealed partial record Open : Order
            {
                public NonEmptyList<Line> Lines { get; private init; }
                [Transition] public Decision<Paid> Pay(PaymentId payment) => Become.Paid(payment);
                [Transition] public Decision<Open> Add(Line line) => Stay(this with { Lines = Lines.Add(line) });
                [Invariant] private Refused? HasRoom() => Lines.Count > 3 ? Refuse("full", "Full.") : null;
            }

            [State("paid")]
            public sealed partial record Paid : Order
            {
                public NonEmptyList<Line> Lines { get; private init; }
                public PaymentId Payment { get; private init; }
            }
        }

        public sealed class Anyone : IPolicy
        {
            public bool Allows(System.Security.Claims.ClaimsPrincipal user) => true;
        }
        """;

    public const string PayOrder = """
        namespace Shop;

        [Feature]
        public static partial class PayOrder
        {
            [Post("/orders/{id}/pay"), Authorize<Anyone>]
            public sealed record Request(OrderId Id, PaymentId Payment);

            [Handle] private static Decision<Order.Paid> Handle(Request request, [Load] Order.Open order) => order.Pay(request.Payment);
        }
        """;
}
