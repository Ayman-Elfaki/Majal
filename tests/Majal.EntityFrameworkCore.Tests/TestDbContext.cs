using Microsoft.EntityFrameworkCore;

namespace Majal.EntityFrameworkCore.Tests;

public sealed class TestDbContext(
    DbContextOptions<TestDbContext> options,
    string locale = "en-US",
    TimeProvider? clock = null)
    : MajalDbContext<string>(options, locale)
{
    public DbSet<Note> Notes => Set<Note>();
    public DbSet<LogEntry> LogEntries => Set<LogEntry>();
    public DbSet<Article> Articles => Set<Article>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Todo> Todos => Set<Todo>();
    public DbSet<TaggedTodo> TaggedTodos => Set<TaggedTodo>();
    public DbSet<Basket> Baskets => Set<Basket>();

    protected override TimeProvider TimeProvider => clock ?? TimeProvider.System;

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.RegisterValueObjectsConventions();
    }
}

/// <summary>A clock that only moves when told to.</summary>
public sealed class ManualClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; private set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan by) => Now += by;
}
