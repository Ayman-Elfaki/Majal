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
}
