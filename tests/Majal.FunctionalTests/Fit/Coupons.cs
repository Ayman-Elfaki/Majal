namespace Majal.FunctionalTests.Fit;

[Id]
public readonly partial record struct CouponId;

[Id]
public readonly partial record struct RedemptionId;

[ValueObject<string>]
public sealed partial record CouponCode
{
    [Normalize]
    private static string Upper(string value) => value.Trim().ToUpperInvariant();

    [Rule]
    private static Refused? HasShape(string value) => value.Length is >= 3 and <= 32 && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
        ? null
        : new Refused("coupon_code", "A code has 3 to 32 letters, digits and hyphens.");
}

public enum DiscountKind
{
    Percent,
    Amount,
}

public sealed record Discount(DiscountKind Kind, decimal Value, Money? AtMost);

public sealed record Period(DateTimeOffset? From, DateTimeOffset? To);

/// <summary>The sessions a coupon is for: a record with lists and records inside, which is stored as one JSON column.</summary>
public sealed record Sessions(ValueList<DateOnly> Dates, ValueList<DayOfWeek> Weekdays, ValueList<Hours> Hours);

public sealed record Hours(TimeOnly From, TimeOnly To);

public enum CouponStatus
{
    Scheduled,
    Active,
    Ended,
    UsedUp,
}

/// <summary>
/// A code that takes money off. Being scheduled, ended or used up follows from the clock and the uses, so it is computed;
/// only what somebody decides is a state.
/// </summary>
[Aggregate, Auditable]
public closed partial record Coupon
{
    public CouponId Id { get; private init; }

    public CouponCode Code { get; private init; }

    public Discount Discount { get; private init; }

    /// <summary>The branch it is for; every branch without one.</summary>
    [ScopeKey]
    public BranchId? Branch { get; private init; }

    public Sessions Sessions { get; private init; }

    public Period Period { get; private init; }

    public int? MaxUses { get; private init; }

    public int Uses { get; private init; }

    [Factory]
    public static Decision<Enabled> Create(CouponCode code, Discount discount, BranchId? branch, Sessions sessions, Period period, int? maxUses) =>
        Start.Enabled(CouponId.New(), code, discount, branch, sessions, period, maxUses, 0);

    public CouponStatus StatusAt(DateTimeOffset now) =>
        Period.From > now ? CouponStatus.Scheduled
        : Period.To <= now ? CouponStatus.Ended
        : Uses >= MaxUses ? CouponStatus.UsedUp
        : CouponStatus.Active;

    [Invariant]
    private Refused? DiscountFits() => Discount switch
    {
        { Value: <= 0 } => Refuse("coupon_discount", "A discount is more than 0."),
        { Kind: DiscountKind.Percent, Value: > 100 } => Refuse("coupon_discount", "A percentage is at most 100."),
        { Kind: DiscountKind.Amount, AtMost: not null } => Refuse("coupon_discount", "Only a percentage is capped."),
        _ => null,
    };

    [Invariant]
    private Refused? EndsAfterItStarts() => Period.To <= Period.From ? Refuse("coupon_period", "It must end after it starts.") : null;

    [State("enabled")]
    public sealed partial record Enabled : Coupon
    {
        [Transition]
        public Decision<Enabled> Use(DateTimeOffset now) => StatusAt(now) switch
        {
            CouponStatus.Scheduled => Refuse("coupon_not_started", "This coupon cannot be used yet."),
            CouponStatus.Ended => Refuse("coupon_expired", "This coupon has expired."),
            CouponStatus.UsedUp => Refuse("coupon_used_up", "This coupon has been used up."),
            _ => Stay(this with { Uses = Uses + 1 }),
        };

        [Transition]
        public Decision<Disabled> Disable() => Become.Disabled();

        [Transition]
        public Decision<Deleted> Delete() => Become.Deleted();
    }

    [State("disabled")]
    public sealed partial record Disabled : Coupon
    {
        [Transition]
        public Decision<Enabled> Enable() => Become.Enabled();

        [Transition]
        public Decision<Deleted> Delete() => Become.Deleted();
    }

    [State("deleted", Hidden = true)]
    public sealed partial record Deleted : Coupon
    {
        [Transition]
        public Decision<Disabled> Restore() => Become.Disabled();
    }
}

/// <summary>One use of a coupon. There can be thousands and each can be given back, so it is not part of the coupon.</summary>
[Aggregate]
public closed partial record Redemption
{
    public RedemptionId Id { get; private init; }

    public CouponId Coupon { get; private init; }

    public OrderId Order { get; private init; }

    public CustomerId? Customer { get; private init; }

    [Factory]
    public static Decision<Held> Hold(CouponId coupon, OrderId order, CustomerId? customer) => Start.Held(RedemptionId.New(), coupon, order, customer);

    [State("held")]
    public sealed partial record Held : Redemption
    {
        [Transition]
        public Decision<Released> Release(DateTimeOffset now) => Become.Released(now);
    }

    [State("released")]
    public sealed partial record Released : Redemption
    {
        public DateTimeOffset At { get; private init; }
    }
}

[Repository<Coupon>]
public partial interface ICoupons
{
    Task<Coupon?> WithCodeAsync(CouponCode code, CancellationToken cancellationToken) => FindAsync(row => row.Code == code, cancellationToken);
}

/// <summary>Nothing to do for an order without a coupon.</summary>
[Feature]
public static partial class UseCoupon
{
    [Reacts<OrderPlaced>]
    private static Decision<Coupon.Enabled>? Handle(OrderPlaced placed, [Load] Coupon.Enabled? coupon, IRepository<Redemption, RedemptionId> redemptions, TimeProvider clock)
    {
        if (coupon is null) return null;
        // A reaction sees every branch, so this is not left to the scope.
        if (coupon.Branch is { } branch && branch != placed.Branch) return new Refused("coupon_other_branch", "This coupon is for another branch.");
        _ = redemptions.Save(Redemption.Hold(coupon.Id, placed.Order, placed.Customer));
        return coupon.Use(clock.GetUtcNow());
    }
}

/// <summary>What a coupon takes off, which needs the clock.</summary>
[DomainService]
public sealed class Discounts(TimeProvider clock)
{
    public decimal Of(Coupon coupon, Money total)
    {
        if (coupon.StatusAt(clock.GetUtcNow()) != CouponStatus.Active) return 0;
        if (coupon.Discount.Kind == DiscountKind.Amount) return Math.Min(coupon.Discount.Value, total.Value);
        return Math.Min(Math.Round(total.Value * coupon.Discount.Value / 100, 2), coupon.Discount.AtMost?.Value ?? decimal.MaxValue);
    }
}

public sealed record Quote(decimal Off, DiscountKind Kind, DiscountKind? Capped, Money? AtMost);

[Feature]
public static partial class QuoteCoupon
{
    [Get("/coupons/{code}/quote"), Public]
    public sealed record Request(CouponCode Code, Money Total);

    [Handle]
    private static async Task<Answer<Quote>> Handle(Request request, ICoupons coupons, Discounts discounts, CancellationToken ct) =>
        await coupons.WithCodeAsync(request.Code, ct) switch
        {
            Coupon.Enabled coupon => new Quote(discounts.Of(coupon, request.Total), coupon.Discount.Kind, null, coupon.Discount.AtMost),
            Coupon.Disabled => new Refused("coupon_disabled", "This coupon is switched off."),
            _ => default,
        };
}

[Feature]
public static partial class DeleteCoupon
{
    [Delete("/coupons/{id}"), Authorize<IsStaff>]
    public sealed record Request(CouponId Id);

    [Handle]
    private static Decision<Coupon.Deleted> Handle(Request request, [Load] Coupon coupon) => coupon switch
    {
        Coupon.Enabled enabled => enabled.Delete(),
        Coupon.Disabled disabled => disabled.Delete(),
        Coupon.Deleted => new Refused("coupon_deleted", "It is deleted already."),
    };
}

[Feature]
public static partial class RestoreCoupon
{
    [Post("/coupons/{id}/restore"), Authorize<IsStaff>]
    public sealed record Request(CouponId Id);

    [Handle]
    private static Decision<Coupon.Disabled> Handle(Request request, [Load] Coupon.Deleted coupon) => coupon.Restore();
}
