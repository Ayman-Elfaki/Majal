using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Majal.EntityFrameworkCore.Tests;

public class AggregateInterceptorTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ChangingTheAggregate_IncrementsItsVersion()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;
        using var context = new TestDbContext(options);
        context.Database.EnsureCreated();

        var basket = Basket.Open("Alice");
        context.Baskets.Add(basket);
        context.SaveChanges();
        Assert.Equal(0u, basket.Version);

        basket.Rename("Bob");
        context.SaveChanges();

        Assert.Equal(1u, basket.Version);
    }

    [Fact]
    public void ChangingOnlyAChild_StillUpdatesTheRoot()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var clock = new ManualClock(Start);
        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;
        using var context = new TestDbContext(options, clock: clock);
        context.Database.EnsureCreated();

        var basket = Basket.Open("Alice");
        context.Baskets.Add(basket);
        context.SaveChanges();

        clock.Advance(TimeSpan.FromMinutes(1));
        basket.Add("Laptop");
        context.SaveChanges();

        Assert.Equal(Start.AddMinutes(1), basket.UpdatedAt);
        Assert.Equal(1u, basket.Version);
    }

    [Fact]
    public void NewChildReachedThroughANavigation_IsInserted()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;
        using (var setup = new TestDbContext(options))
        {
            setup.Database.EnsureCreated();
            setup.Baskets.Add(Basket.Open("Alice"));
            setup.SaveChanges();
        }

        using (var context = new TestDbContext(options))
        {
            var basket = context.Baskets.Include(b => b.Lines).Single();
            basket.Add("Laptop");
            context.SaveChanges();
        }

        using var read = new TestDbContext(options);
        Assert.Equal("Laptop", read.Baskets.Include(b => b.Lines).Single().Lines.Single().Product);
    }

    [Fact]
    public void ConcurrentChanges_ToTheSameAggregate_AreRejected()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;
        using (var setup = new TestDbContext(options))
        {
            setup.Database.EnsureCreated();
            setup.Baskets.Add(Basket.Open("Alice"));
            setup.SaveChanges();
        }

        using var first = new TestDbContext(options);
        using var second = new TestDbContext(options);
        var mine = first.Baskets.Single();
        var theirs = second.Baskets.Single();

        mine.Rename("Bob");
        first.SaveChanges();

        theirs.Rename("Carol");
        Assert.Throws<DbUpdateConcurrencyException>(() => second.SaveChanges());
    }

    [Fact]
    public void DomainEvents_AreNotMapped()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;
        using var context = new TestDbContext(options);

        var basket = context.Model.FindEntityType(typeof(Basket))!;

        Assert.Null(basket.FindProperty(nameof(Basket.DomainEvents)));
        Assert.Null(basket.FindNavigation(nameof(Basket.DomainEvents)));
        Assert.True(basket.FindProperty(nameof(Basket.Version))!.IsConcurrencyToken);
        Assert.Equal(Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never,
            basket.FindProperty(nameof(Basket.Id))!.ValueGenerated);
    }

    [Fact]
    public void BrokenInvariant_OnAChangedRoot_AbortsTheSave()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;
        using (var setup = new TestDbContext(options))
        {
            setup.Database.EnsureCreated();
            setup.Baskets.Add(Basket.Open("Alice"));
            setup.SaveChanges();
        }

        using var context = new TestDbContext(options);
        var basket = context.Baskets.Single();
        basket.Rename(" ");

        var broken = Assert.Throws<DomainException>(() => context.SaveChanges());

        Assert.Equal("basket_owner_required", broken.Code);
        Assert.Equal(0u, basket.Version);
        using var fresh = new TestDbContext(options);
        Assert.Equal("Alice", fresh.Baskets.Single().Owner);
    }

    [Fact]
    public void BrokenInvariant_OnANewAggregate_AbortsTheInsert()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;
        using var context = new TestDbContext(options);
        context.Database.EnsureCreated();

        context.Baskets.Add(Basket.Open(""));

        Assert.Throws<DomainException>(() => context.SaveChanges());
        using var fresh = new TestDbContext(options);
        Assert.Empty(fresh.Baskets);
    }

    [Fact]
    public void BrokenInvariant_AfterOnlyAChildChanged_AbortsTheSave_AndTheRootIsStillSavedOnceFixed()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;
        using var context = new TestDbContext(options);
        context.Database.EnsureCreated();
        var basket = Basket.Open("Alice");
        for (var i = 0; i < Basket.MaxLines; i++) basket.Add($"Item {i}");
        context.Baskets.Add(basket);
        context.SaveChanges();

        var extra = basket.Add("One too many");
        var broken = Assert.Throws<DomainException>(() => context.SaveChanges());
        Assert.Equal("basket_too_many_lines", broken.Code);

        // The failed save already read the touched marker. Take the line back without touching the root again: the
        // root must still be written once the rule holds.
        basket.UndoLastLineWithoutTouching();
        context.Entry(extra).State = EntityState.Detached;
        context.SaveChanges();

        Assert.Equal(1u, basket.Version);
    }

    [Fact]
    public void Invariants_OfAggregatesTheSaveDoesNotWrite_AreNotChecked()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;
        using (var setup = new TestDbContext(options))
        {
            setup.Database.EnsureCreated();
            setup.Baskets.Add(Basket.Open("Alice"));
            setup.SaveChanges();
            var table = setup.Model.FindEntityType(typeof(Basket))!.GetTableName();
            setup.Database.ExecuteSqlRaw($"UPDATE \"{table}\" SET \"Owner\" = ''"); // a row from before the rule existed
        }

        using var context = new TestDbContext(options);
        _ = context.Baskets.Single();
        context.Baskets.Add(Basket.Open("Bob"));

        context.SaveChanges();

        Assert.Equal(2, context.Baskets.Count());
    }
}
