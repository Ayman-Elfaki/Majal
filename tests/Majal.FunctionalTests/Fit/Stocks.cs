using System.Linq.Expressions;

namespace Majal.FunctionalTests.Fit;

[Id]
public readonly partial record struct StockId;

[Id]
public readonly partial record struct MovementId;

public enum MovementKind
{
    Receive,
    Adjustment,
    Sale,
    Return,
}

[Entity]
public sealed partial record StockMovement(MovementId Id, MovementKind Kind, int Quantity, int QuantityAfter, Reason Reason, OrderId? Order, DateTimeOffset At);

/// <summary>How many of an item a branch has. Its history only grows, so it is never loaded.</summary>
[Aggregate]
public sealed partial record Stock
{
    public const int MaxMovement = 100_000;

    public StockId Id { get; private init; }

    public ItemId Item { get; private init; }

    [ScopeKey]
    public BranchId Branch { get; private init; }

    public int Quantity { get; private init; }

    public AppendOnly<StockMovement> Movements { get; private init; }

    [Factory]
    public static Decision<Stock> Open(ItemId item, BranchId branch) => Start.New(StockId.New(), item, branch, 0, AppendOnly<StockMovement>.None);

    [Transition]
    public Decision<Stock> Receive(int quantity, Reason reason, DateTimeOffset now) => Move(MovementKind.Receive, quantity, reason, null, now);

    [Transition]
    public Decision<Stock> Adjust(int change, Reason reason, DateTimeOffset now) => Move(MovementKind.Adjustment, change, reason, null, now);

    [Transition]
    public Decision<Stock> Take(int quantity, OrderId order, DateTimeOffset now) => Move(MovementKind.Sale, -quantity, Reason.Create("Sold"), order, now);

    [Transition]
    public Decision<Stock> Restore(int quantity, OrderId order, DateTimeOffset now) => Move(MovementKind.Return, quantity, Reason.Create("Sale canceled"), order, now);

    [Invariant]
    private Refused? NotNegative() => Quantity >= 0 ? null : Refuse("out_of_stock", "There is not enough stock.");

    private Decision<Stock> Move(MovementKind kind, int change, Reason reason, OrderId? order, DateTimeOffset now) => Math.Abs(change) is 0 or > MaxMovement
        ? Refuse("movement_size", $"A movement is from 1 to {MaxMovement} items.")
        : Stay(this with { Quantity = Quantity + change, Movements = Movements.Add(new StockMovement(MovementId.New(), kind, change, Quantity + change, reason, order, now)) });
}

public sealed record StockOf(ItemId Item, BranchId Branch) : ISpecification<StockRow>
{
    public Expression<Func<StockRow, bool>> Where => row => row.Item == Item && row.Branch == Branch;
}

/// <summary>Moves stock for whole orders.</summary>
[Service]
public sealed class Warehouse(IRepository<Stock, StockId, StockRow> stocks, TimeProvider clock)
{
    public async Task<Refused?> MoveAsync(OrderId order, BranchId branch, EntityList<OrderItem> items, bool isReturn, CancellationToken cancellationToken)
    {
        foreach (var item in items)
        {
            if (await stocks.FindAsync(new StockOf(item.Id, branch), cancellationToken) is not { } stock) return new Refused("out_of_stock", $"There is no {item.Name} at this branch.");
            var moved = isReturn ? stock.Restore(item.Quantity, order, clock.GetUtcNow()) : stock.Take(item.Quantity, order, clock.GetUtcNow());
            if (!stocks.Save(moved).IsAccepted(out _, out var refusal)) return refusal;
        }

        return null;
    }
}

/// <summary>An order and its stock change together, or neither does.</summary>
[Feature]
public static partial class TakeStock
{
    [Reacts<OrderPlaced>]
    private static Task<Refused?> Handle(OrderPlaced placed, Warehouse warehouse, CancellationToken ct) =>
        warehouse.MoveAsync(placed.Order, placed.Branch, placed.Items, isReturn: false, ct);
}

[Feature]
public static partial class ReturnStock
{
    [Reacts<OrderCanceled>]
    private static Task<Refused?> Handle(OrderCanceled canceled, Warehouse warehouse, CancellationToken ct) =>
        warehouse.MoveAsync(canceled.Order, canceled.Branch, canceled.Items, isReturn: true, ct);
}
