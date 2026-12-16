using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Majal.EntityFrameworkCore.Tests;

[Entity]
public sealed partial class Ticket
{
    [ScopeKey]
    public Guid BranchId { get; private init; }

    public string Title { get; private set; } = string.Empty;

    public static Ticket In(Guid branchId, string title) => new() { BranchId = branchId, Title = title };
}

[Entity]
public sealed partial class Announcement
{
    [ScopeKey]
    public Guid? BranchId { get; private init; }

    public string Text { get; private set; } = string.Empty;

    public static Announcement In(Guid? branchId, string text) => new() { BranchId = branchId, Text = text };
}

[Entity]
public sealed partial class Wallet
{
    [ScopeKey(Filtered = false)]
    public Guid CustomerId { get; private init; }

    public string Name { get; private set; } = string.Empty;

    public static Wallet For(Guid customerId, string name) => new() { CustomerId = customerId, Name = name };
}

public sealed class ScopedDbContext(DbContextOptions<ScopedDbContext> options, IDataScope<Guid> scope)
    : MajalDbContext(options), IScopedDbContext<Guid>
{
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<Announcement> Announcements => Set<Announcement>();
    public DbSet<Wallet> Wallets => Set<Wallet>();

    public IDataScope<Guid> Scope { get; } = scope;
}

public sealed class ScopeAndQueryTests : IDisposable
{
    private static readonly Guid North = Guid.CreateVersion7();
    private static readonly Guid South = Guid.CreateVersion7();
    private static readonly Guid Alice = Guid.CreateVersion7();
    private static readonly Guid Bob = Guid.CreateVersion7();

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<ScopedDbContext> _options;

    public ScopeAndQueryTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<ScopedDbContext>().UseSqlite(_connection).Options;

        using var setup = Context(DataScope<Guid>.Unrestricted);
        setup.Database.EnsureCreated();
        setup.Tickets.AddRange(Ticket.In(North, "Leak"), Ticket.In(South, "Noise"));
        setup.Announcements.AddRange(Announcement.In(null, "Everyone"), Announcement.In(North, "North only"));
        setup.Wallets.AddRange(Wallet.For(Alice, "Alice's"), Wallet.For(Bob, "Bob's"));
        setup.SaveChanges();
    }

    public void Dispose() => _connection.Dispose();

    private ScopedDbContext Context(IDataScope<Guid> scope) => new(_options, scope);

    [Fact]
    public void RestrictedScope_SeesOnlyItsOwnRows()
    {
        using var north = Context(DataScope<Guid>.To(North));

        Assert.Equal(["Leak"], north.Tickets.Select(t => t.Title).ToList());
    }

    [Fact]
    public void UnrestrictedScope_SeesEveryRow()
    {
        using var everyone = Context(DataScope<Guid>.Unrestricted);

        Assert.Equal(2, everyone.Tickets.Count());
    }

    [Fact]
    public void Scope_IsReadPerContext_NotOnceForTheModel()
    {
        using var north = Context(DataScope<Guid>.To(North));
        using var south = Context(DataScope<Guid>.To(South));

        Assert.Equal("Leak", north.Tickets.Single().Title);
        Assert.Equal("Noise", south.Tickets.Single().Title);
    }

    [Fact]
    public void RowsWithoutAScopeKey_AreVisibleOnlyToAnUnrestrictedScope()
    {
        using var north = Context(DataScope<Guid>.To(North));
        using var everyone = Context(DataScope<Guid>.Unrestricted);

        Assert.Equal(["North only"], north.Announcements.Select(a => a.Text).ToList());
        Assert.Equal(2, everyone.Announcements.Count());
    }

    [Fact]
    public void ScopeFilter_IsNamed_AndCanBeLiftedAlone()
    {
        using var north = Context(DataScope<Guid>.To(North));

        Assert.Equal(2, north.Tickets.IgnoreQueryFilters(MajalQueryFilters.ScopeOnly).Count());
    }

    [Fact]
    public void UnfilteredScopeKey_AddsNoFilter()
    {
        using var north = Context(DataScope<Guid>.To(North));

        Assert.Equal(2, north.Wallets.Count());
    }

    [Fact]
    public async Task GetAsync_FindsTheEntity_OrThrowsNotFound()
    {
        await using var everyone = Context(DataScope<Guid>.Unrestricted);
        var leak = everyone.Tickets.Single(t => t.Title == "Leak");
        var ct = TestContext.Current.CancellationToken;

        Assert.Same(leak, await everyone.Tickets.GetAsync(leak.Id, ct));
        var missing = await Assert.ThrowsAsync<NotFoundException>(() => everyone.Tickets.GetAsync(Guid.CreateVersion7(), ct));
        Assert.Equal(nameof(Ticket), missing.Resource);
    }

    [Fact]
    public async Task GetAsync_DoesNotFindARowTheScopeHides()
    {
        await using var everyone = Context(DataScope<Guid>.Unrestricted);
        var noise = everyone.Tickets.Single(t => t.Title == "Noise");
        await using var north = Context(DataScope<Guid>.To(North));

        await Assert.ThrowsAsync<NotFoundException>(() =>
            north.Tickets.GetAsync(noise.Id, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetOwnedAsync_ReturnsOnlyTheOwnersRow()
    {
        await using var db = Context(DataScope<Guid>.Unrestricted);
        var alices = db.Wallets.Single(w => w.Name == "Alice's");
        var ct = TestContext.Current.CancellationToken;

        Assert.Same(alices, await db.Wallets.GetOwnedAsync(Alice, alices.Id, ct));
        await Assert.ThrowsAsync<NotFoundException>(() => db.Wallets.GetOwnedAsync(Bob, alices.Id, ct));
    }

    [Fact]
    public async Task EnsureUniqueAsync_RejectsAClash_ButNotTheEntityItself()
    {
        await using var db = Context(DataScope<Guid>.Unrestricted);
        var leak = db.Tickets.Single(t => t.Title == "Leak");
        var ct = TestContext.Current.CancellationToken;

        var clash = await Assert.ThrowsAsync<DomainException>(() =>
            db.Tickets.EnsureUniqueAsync(t => t.Title == "Leak", null, "The title is taken.", cancellationToken: ct));
        Assert.Equal("not_unique", clash.Code);

        await db.Tickets.EnsureUniqueAsync(t => t.Title == "Leak", leak, "The title is taken.", cancellationToken: ct);
    }
}
