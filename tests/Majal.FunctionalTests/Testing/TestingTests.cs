using System.Security.Claims;
using Majal.Testing;
using Microsoft.EntityFrameworkCore;

namespace Majal.FunctionalTests.Testing;

[Module("loans")]
public sealed partial class LoanModule;

[Include<LoanModule>]
public sealed class LoanDb(DbContextOptions<LoanDb> options) : MajalDbContext(options);

[Id]
public readonly partial record struct LoanId;

[ValueObject<string>]
public sealed partial record Title;

public sealed record BookLent(LoanId Loan) : IDomainEvent;

public sealed record BookLate(LoanId Loan) : IDomainEvent;

/// <summary>A book that somebody has, for two weeks.</summary>
[Workflow]
public closed partial record Loan
{
    public LoanId Id { get; private init; }

    public Title Title { get; private init; }

    [Factory]
    public static Decision<Out> Lend(Title title) => title.Value == "Atlas" ? new Refused("not_lent", "The atlas stays here.") : Start.Out(LoanId.New(), title, 0).Raise(loan => new BookLent(loan.Id));

    [Transition]
    public Decision<Loan> Settle() => this is Out lent ? Any(lent.Return()) : Stay(this);

    [State("out")]
    public sealed partial record Out : Loan
    {
        public int Reminders { get; private init; }

        [Timeout(Days = 14)]
        private Decision<Loan> Remind() => Title.Value == "Broken" ? Refuse("broken", "This one never moves on.")
            : Reminders == 2 ? Any(Become.Lost()) : Any(Stay(this with { Reminders = Reminders + 1 }).Raise(new BookLate(Id)));

        [Transition]
        public Decision<Returned> Return() => Become.Returned();
    }

    [State("returned")]
    public sealed partial record Returned : Loan;

    [State("lost")]
    public sealed partial record Lost : Loan;
}

[Id]
public readonly partial record struct NoteId;

[Aggregate]
public sealed partial record Note
{
    public NoteId Id { get; private init; }

    public string Text { get; private init; }

    [Factory]
    public static Decision<Note> Write(string text) => text == "" ? new Refused("no_text", "Say something.") : Start.New(NoteId.New(), text);
}

[Feature]
public static partial class NoteLent
{
    [Reacts<BookLent>]
    private static Decision<Note> Handle(BookLent lent) => Note.Write($"lent {lent.Loan.Value}");
}

[Feature]
public static partial class NoteLate
{
    [On<BookLate>]
    private static Decision<Note> Handle(BookLate late) => Note.Write("late");
}

[Feature]
public static partial class TakeNote
{
    [Job]
    public sealed partial record Input(string Text);

    [Handle]
    private static Decision<Note> Handle(Input input) => Note.Write(input.Text);
}

public sealed class IsReader : IPolicy
{
    public bool Allows(ClaimsPrincipal user) => user.IsInRole("reader");
}

[Feature]
public static partial class LendBook
{
    [Post("/loans"), Authorize<IsReader>]
    public sealed record Request(Title Title, int? Weeks = null, ValueList<string>? Tags = null);

    [Validate]
    private static IEnumerable<Invalid> Check(Request request)
    {
        if (request.Weeks is < 1) yield return new Invalid("weeks", "weeks_range", "At least one.");
    }

    [Handle]
    private static Decision<Loan.Out> Handle(Request request) => Loan.Lend(request.Title);
}

/// <summary>Majal.Testing itself: what it runs, and what it says when something is not as expected.</summary>
public sealed class TestingTests
{
    private static readonly ClaimsPrincipal Reader = TestUser.InRole("reader");

    private static Task<TestApp<LoanDb>> StartAsync() => TestApp<LoanDb>.StartAsync(majal => majal.Module<LoanModule>().RetryAfter());

    private static async Task<string[]> NotesAsync(TestApp<LoanDb> app) => [.. await app.RowsAsync((IQueryable<NoteRow> notes) => notes.Select(n => n.Text))];

    [Fact]
    public async Task What_is_given_is_history_but_its_time_runs()
    {
        await using var app = await StartAsync();
        var loan = await app.GivenAsync(Loan.Lend(Title.Create("Dune")));
        Assert.Equal((1, 0), (loan.Version, (await NotesAsync(app)).Length));

        await app.AdvanceAsync(TimeSpan.FromDays(13.9));
        Assert.Equal(0, (await app.ThenAsync<Loan.Out>(loan.Id)).Reminders);
        await app.AdvanceAsync(TimeSpan.FromDays(0.1));
        Assert.Equal(1, (await app.ThenAsync<Loan.Out>(loan.Id)).Reminders);
        Assert.Equal(["late"], await NotesAsync(app));

        await app.AdvanceAsync(TimeSpan.FromDays(14));
        await app.AdvanceAsync(TimeSpan.FromDays(14));
        await app.ThenAsync<Loan.Lost>(loan.Id);
    }

    [Fact]
    public async Task What_happens_is_reacted_to()
    {
        await using var app = await StartAsync();
        var lent = new BookLent(LoanId.New());

        (await app.WhenAsync(lent)).Raised(lent);

        Assert.Equal([$"lent {lent.Loan.Value}"], await NotesAsync(app));
    }

    [Fact]
    public async Task A_job_answers()
    {
        await using var app = await StartAsync();

        (await app.WhenAsync(new TakeNote.Input("hello"))).Succeeded();
        (await app.WhenAsync(new TakeNote.Input(""))).Refused("no_text");

        Assert.Equal(["hello"], await NotesAsync(app));
    }

    [Fact]
    public async Task A_request_runs_with_its_policy_and_its_validation()
    {
        await using var app = await StartAsync();
        var request = new LendBook.Request(Title.Create("Dune"));

        var reply = await app.WhenAsync(request with { Tags = ["a", "b"] }, Reader);
        Assert.Equal(reply.Created<LoanId>(), reply.Raised<BookLent>().Loan);
        (await app.WhenAsync(request)).NeedsSignIn();
        (await app.WhenAsync(request, TestUser.InRole("guest"))).Refused("forbidden");
        (await app.WhenAsync(request with { Weeks = 0 }, Reader)).Rejected("weeks weeks_range");
        Assert.Empty((await app.WhenAsync(request with { Title = Title.Create("Atlas") }, Reader)).Events);
    }

    [Fact]
    public async Task What_fails_in_the_background_fails_the_test()
    {
        await using var app = await StartAsync();
        await app.GivenAsync(Loan.Lend(Title.Create("Broken")));

        var failure = await Assert.ThrowsAsync<ExpectationException>(() => app.AdvanceAsync(TimeSpan.FromDays(14)));

        Assert.Contains("broken", failure.Message);
        // It is reported once.
        await app.RunDueWorkAsync();
    }

    [Fact]
    public async Task Apps_do_not_share_anything()
    {
        var apps = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => StartAsync()));
        await Task.WhenAll(apps.SelectMany((app, i) => Enumerable.Range(0, i).Select(_ => app.WhenAsync(new TakeNote.Input("hello")))));

        var counts = await Task.WhenAll(apps.Select(async app => (await NotesAsync(app)).Length));
        foreach (var app in apps) await app.DisposeAsync();

        Assert.Equal(Enumerable.Range(0, 8), counts);
    }

    [Fact]
    public async Task What_is_not_as_expected_is_said()
    {
        await using var app = await StartAsync();
        var loan = await app.GivenAsync(Loan.Lend(Title.Create("Dune")));
        var (unknown, lent) = (LoanId.New(), new BookLent(loan.Id));
        var reply = await app.WhenAsync(new LendBook.Request(Title.Create("Atlas")), Reader);

        await SaysAsync("What is given was refused: not_lent (The atlas stays here.).", () => app.GivenAsync(Loan.Lend(Title.Create("Atlas"))));
        await SaysAsync($"Expected Loan.Lost {loan.Id}, but it is Loan.Out.", () => app.ThenAsync<Loan.Lost>(loan.Id));
        await SaysAsync($"Expected Loan.Out {unknown}, but there is none.", () => app.ThenAsync<Loan.Out>(unknown));
        Says("Expected it to succeed, but it was refused: not_lent (The atlas stays here.).", () => reply.Succeeded());
        Says("Expected the refusal late, but it was not_lent (The atlas stays here.).", () => reply.Refused("late"));
        Says("Expected the errors title empty, but it was refused: not_lent (The atlas stays here.).", () => reply.Rejected("title empty"));

        var decided = Given.That(loan).When(l => l.Return());
        Says("Expected the refusal late, but it became Loan.Returned.", () => decided.Refused("late"));
        Says($"Expected {lent}, but it raised no event.", () => decided.Raised(lent));
        var dune = Given.When(() => Loan.Lend(Title.Create("Dune")));
        Says($"Expected one BookLate, but it raised {new BookLent(dune.State.Id)}.", () => dune.Raised<BookLate>());
        Says("Expected it to be accepted, but it was refused: not_lent (The atlas stays here.).", () => _ = Given.When(() => Loan.Lend(Title.Create("Atlas"))).State);
        Says("Expected Loan.Lost, but it became Loan.Returned.", () => Given.That(loan).When(l => l.Settle()).Became<Loan.Lost>());

        Assert.Contains("NoteId is no request", (await Assert.ThrowsAsync<ArgumentException>(() => app.WhenAsync(NoteId.New()))).Message);
        Assert.Contains("Loan has an LoanId", (await Assert.ThrowsAsync<ArgumentException>(() => app.ThenAsync<Loan.Out>(NoteId.New()))).Message);

        static void Says(string message, Action act) => Assert.Equal(message, Assert.Throws<ExpectationException>(act).Message);
        static async Task SaysAsync(string message, Func<Task> act) => Assert.Equal(message, (await Assert.ThrowsAsync<ExpectationException>(act)).Message);
    }
}
