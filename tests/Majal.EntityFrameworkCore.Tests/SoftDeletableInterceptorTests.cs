using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Majal.EntityFrameworkCore.Tests;

public class SoftDeletableInterceptorTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void RemovingEntity_SoftDeletes_InsteadOfRemovingRow()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var clock = new ManualClock(Start);

        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;
        using var context = new TestDbContext(options, clock: clock);
        context.Database.EnsureCreated();

        var note = new Note { Text = "Remember this" };
        context.Notes.Add(note);
        context.SaveChanges();

        context.Notes.Remove(note);
        context.SaveChanges();

        Assert.Empty(context.Notes.ToList());

        var deleted = context.Notes.IgnoreQueryFilters(MajalQueryFilters.SoftDeleteOnly).Single();
        Assert.True(deleted.IsDeleted);
        Assert.Equal(Start, deleted.DeletedAt);
    }

    [Fact]
    public void DeleteMethod_HidesTheRow_AndRestoreBringsItBack()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;
        using var context = new TestDbContext(options);
        context.Database.EnsureCreated();

        var note = new Note { Text = "Remember this" };
        context.Notes.Add(note);
        context.SaveChanges();

        note.Delete(Start);
        context.SaveChanges();
        Assert.Empty(context.Notes.ToList());

        note.Restore();
        context.SaveChanges();
        Assert.Single(context.Notes.ToList());
    }

    [Fact]
    public void SoftDeleteFilter_IsNamed_SoOtherFiltersStillApply()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;
        using var context = new TestDbContext(options);

        var filters = context.Model.FindEntityType(typeof(Note))!.GetDeclaredQueryFilters();

        Assert.Contains(filters, f => f.Key == MajalQueryFilters.SoftDelete);
    }
}
