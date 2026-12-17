using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Majal.EntityFrameworkCore.Tests;

public class AuditableInterceptorTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void InsertingEntity_StampsBothTimestampsFromTheClock()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var clock = new ManualClock(Start);

        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;
        using var context = new TestDbContext(options, clock: clock);
        context.Database.EnsureCreated();

        var entry = new LogEntry { Message = "started" };
        context.LogEntries.Add(entry);
        context.SaveChanges();

        Assert.Equal(Start, entry.CreatedAt);
        Assert.Equal(Start, entry.UpdatedAt);
    }

    [Fact]
    public void UpdatingEntity_MovesOnlyUpdatedAt()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var clock = new ManualClock(Start);

        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;
        using var context = new TestDbContext(options, clock: clock);
        context.Database.EnsureCreated();

        var entry = new LogEntry { Message = "started" };
        context.LogEntries.Add(entry);
        context.SaveChanges();

        clock.Advance(TimeSpan.FromMinutes(5));
        entry.Message = "finished";
        context.SaveChanges();

        Assert.Equal(Start, entry.CreatedAt);
        Assert.Equal(Start.AddMinutes(5), entry.UpdatedAt);
    }

    [Fact]
    public void SavingWithoutChanges_LeavesUpdatedAtAlone()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var clock = new ManualClock(Start);

        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;
        using var context = new TestDbContext(options, clock: clock);
        context.Database.EnsureCreated();

        var entry = new LogEntry { Message = "started" };
        context.LogEntries.Add(entry);
        context.SaveChanges();

        clock.Advance(TimeSpan.FromMinutes(5));
        context.SaveChanges();

        Assert.Equal(Start, entry.UpdatedAt);
    }
}
