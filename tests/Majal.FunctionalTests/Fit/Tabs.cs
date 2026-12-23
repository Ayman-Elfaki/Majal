using System.Linq.Expressions;
using System.Security.Claims;

namespace Majal.FunctionalTests.Fit;

[Id]
public readonly partial record struct TabId;

[Id]
public readonly partial record struct TallyId;

[ValueObject<string>]
public sealed partial record GuestName;

/// <summary>What a guest has had. Nobody at the bar knows its id: it is the open one of this guest, at this branch.</summary>
[Aggregate]
public closed partial record Tab
{
    public TabId Id { get; private init; }

    [ScopeKey]
    public BranchId Branch { get; private init; }

    public GuestName Guest { get; private init; }

    public int Rounds { get; private init; }

    [Factory]
    public static Decision<Open> For(BranchId branch, GuestName guest) => Start.Open(TabId.New(), branch, guest, 1);

    [State("open"), Unique(nameof(Branch), nameof(Guest))]
    public sealed partial record Open : Tab
    {
        [Transition]
        public Decision<Open> AddRound() => Stay(this with { Rounds = Rounds + 1 });

        [Transition]
        public Decision<Settled> Settle() => Become.Settled();

        [Transition]
        public Decision<Voided> Void() => Become.Voided().Raise(new TabVoided(Branch));
    }

    [State("settled")]
    public sealed partial record Settled : Tab;

    [State("voided", Hidden = true)]
    public sealed partial record Voided : Tab
    {
        [Transition]
        public Decision<Open> Restore() => Become.Open();
    }
}

public sealed record TabVoided(BranchId Branch) : IDomainEvent;

/// <summary>How many tabs a branch has voided. It has no states, so a specification finds it as it is.</summary>
[Aggregate, Unique(nameof(Tally.Branch))]
public sealed partial record Tally
{
    public TallyId Id { get; private init; }

    public BranchId Branch { get; private init; }

    public int Voided { get; private init; }

    [Factory]
    public static Decision<Tally> First(BranchId branch) => Start.New(TallyId.New(), branch, 1);

    [Transition]
    public Decision<Tally> Count() => Stay(this with { Voided = Voided + 1 });
}

public sealed record TabOf(BranchId Branch, GuestName Guest) : ISpecification<TabRow>
{
    public Expression<Func<TabRow, bool>> Where => row => row.Branch == Branch && row.Guest == Guest;
}

public sealed record TabsAt(BranchId Branch) : ISpecification<TabRow>
{
    public Expression<Func<TabRow, bool>> Where => row => row.Branch == Branch;
}

public sealed record TallyOf(BranchId Branch) : ISpecification<TallyRow>
{
    public Expression<Func<TallyRow, bool>> Where => row => row.Branch == Branch;
}

/// <summary>The tab of who asks. Everything it needs comes from the running feature, and nothing from the request.</summary>
public sealed record OwnTab(ICaller Caller, ClaimsPrincipal User, TimeProvider Clock) : ISpecification<TabRow>
{
    private GuestName Guest => GuestName.Create(User == Caller.User && Clock.GetUtcNow() > default(DateTimeOffset) ? User.FindFirstValue(ClaimTypes.NameIdentifier)! : "nobody");

    public Expression<Func<TabRow, bool>> Where => row => row.Guest == Guest;
}

/// <summary>Only a manager serves the regulars.</summary>
public sealed class ServesTab : IPolicy<Tab>
{
    public bool Allows(ClaimsPrincipal user, Tab tab) => user.IsInRole("manager") || !tab.Guest.Value.StartsWith("Regular", StringComparison.Ordinal);
}

public sealed record TabView(TabId Id, int Rounds);

/// <summary>Goes on with the open tab, or starts one.</summary>
[Feature]
public static partial class OrderRound
{
    [Post("/tabs"), Authorize<IsStaff>]
    public sealed record Request(BranchId Branch, GuestName Guest);

    [Handle]
    private static Decision<Tab.Open> Handle(Request request, [Load<TabOf>] Tab.Open? tab) => tab is null ? Tab.For(request.Branch, request.Guest) : tab.AddRound();

    [Respond]
    private static TabView View(Tab.Open tab) => new(tab.Id, tab.Rounds);
}

[Feature]
public static partial class AddRound
{
    [Post("/tabs/rounds"), Authorize<IsStaff>, Authorize<ServesTab>]
    public sealed record Request(BranchId Branch, GuestName Guest, long? Version = null);

    [Handle]
    private static Decision<Tab.Open> Handle(Request request, [Load<TabOf>(Version = nameof(Request.Version))] Tab.Open tab) => tab.AddRound();
}

[Feature]
public static partial class VoidTab
{
    [Post("/tabs/{id}/void"), Authorize<IsStaff>]
    public sealed record Request(TabId Id);

    [Handle]
    private static Decision<Tab.Voided> Handle(Request request, [Load] Tab.Open tab) => tab.Void();
}

/// <summary>As many events in one commit as there are tabs.</summary>
[Feature]
public static partial class VoidAll
{
    [Post("/tabs/void"), Authorize<IsStaff>]
    public sealed record Request(BranchId Branch);

    [Handle]
    private static Refused? Handle(Request request, [Load<TabsAt>(Limit = 10)] IReadOnlyList<Tab.Open> tabs, IRepository<Tab, TabId> repository)
    {
        foreach (var tab in tabs)
        {
            if (!repository.Save(tab.Void()).IsAccepted(out _, out var refusal)) return refusal;
        }

        return null;
    }
}

/// <summary>Leaves the old tab and starts another one, so what it answers is new although it loads one.</summary>
[Feature]
public static partial class StartOver
{
    [Post("/tabs/{id}/restart"), Authorize<IsStaff>]
    public sealed record Request(TabId Id);

    [Handle]
    private static Decision<Tab.Open> Handle(Request request, [Load] Tab.Open tab, IRepository<Tab, TabId> repository) =>
        repository.Save(tab.Settle()).Then(_ => Tab.For(tab.Branch, tab.Guest));
}

[Feature]
public static partial class CountVoided
{
    [Reacts<TabVoided>]
    private static Decision<Tally> Handle(TabVoided voided, [Load<TallyOf>] Tally? tally) => tally is null ? Tally.First(voided.Branch) : tally.Count();
}

[Feature]
public static partial class RestoreTab
{
    [Post("/tabs/restore"), Authorize<IsStaff>]
    public sealed record Request(BranchId Branch, GuestName Guest);

    [Handle]
    private static Decision<Tab.Open> Handle(Request request, [Load<TabOf>] Tab.Voided tab) => tab.Restore();
}

/// <summary>In whatever state it is.</summary>
[Feature]
public static partial class ShowTab
{
    [Get("/tabs"), Authorize<IsStaff>]
    public sealed record Request(BranchId Branch, GuestName Guest);

    [Handle]
    private static TabView Handle(Request request, [Load<TabOf>] Tab tab) => new(tab.Id, tab.Rounds);
}

[Feature]
public static partial class ShowOwnTab
{
    [Get("/tabs/mine"), Authorize<IsStaff>]
    public sealed record Request;

    [Handle]
    private static TabView Handle([Load<OwnTab>] Tab.Open tab) => new(tab.Id, tab.Rounds);
}

/// <summary>Whoever may see this tab still has to be allowed to see all the others. It needs all of them, or none.</summary>
[Feature]
public static partial class ListNextTo
{
    [Get("/tabs/{id}/others"), Authorize<ServesTab>]
    public sealed record Request(TabId Id, BranchId Branch);

    [Handle]
    private static List<TabId> Handle(Request request, [Load] Tab.Open tab, [Load<TabsAt>(Limit = 3)] IReadOnlyList<Tab.Open> tabs) => [.. tabs.Where(t => t.Id != tab.Id).Select(t => t.Id)];
}

[Feature]
public static partial class CloseBar
{
    [Post("/tabs/settle"), Authorize<IsStaff>]
    public sealed record Request(BranchId Branch);

    [Handle]
    private static void Handle(Request request, IJobs jobs) => jobs.Enqueue(new SettleTabs.Input(request.Branch));
}

/// <summary>Two at a time change together, or neither does, until all are done.</summary>
[Feature]
public static partial class SettleTabs
{
    [Job]
    public sealed partial record Input(BranchId Branch);

    [Handle]
    private static Refused? Handle(Input input, [Load<TabsAt>(Limit = 2)] Batch<Tab.Open> tabs, IRepository<Tab, TabId> repository, IJobs jobs)
    {
        if (tabs.HasMore) jobs.Enqueue(input);
        foreach (var tab in tabs)
        {
            if (!repository.Save(tab.Settle()).IsAccepted(out _, out var refusal)) return refusal;
        }

        return null;
    }
}
