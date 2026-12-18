using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Majal.EntityFrameworkCore.Tests;

public sealed record ComposedOrderCreated(Guid OrderId) : IDomainEvent;

[Entity, Aggregate, Auditable, SoftDeletable]
public sealed partial class ComposedOrder
{
    public Sku Sku { get; private set; }
    public string Notes { get; private set; } = string.Empty;

    public static ComposedOrder Create(string sku, string notes)
    {
        var order = new ComposedOrder { Sku = Sku.Create(sku), Notes = notes };
        order.Raise(new ComposedOrderCreated(order.Id));
        return order;
    }

    public void UpdateNotes(string notes) => Notes = notes;

    partial void EnsureInvariants() => Guard.NotBlank(Notes, nameof(Notes), "notes_required");
}

public sealed class ComposedPlainDbContext(DbContextOptions<ComposedPlainDbContext> options)
    : DbContext(options)
{
    public DbSet<ComposedOrder> Orders => Set<ComposedOrder>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.UseMajal(this);
    }
}

public sealed class ComposedReactionTracker
{
    public int GenericCalls { get; set; }
    public int ContextCalls { get; set; }
}

public sealed class ComposedOrderReaction(ComposedPlainDbContext db, ComposedReactionTracker tracker)
    : IDomainEventReaction<ComposedOrderCreated>, IDomainEventReaction<ComposedOrderCreated, DbContext>
{
    public Task ReactAsync(ComposedOrderCreated domainEvent, CancellationToken cancellationToken = default)
    {
        tracker.GenericCalls++;
        return Task.CompletedTask;
    }

    public Task ReactAsync(ComposedOrderCreated domainEvent, DbContext context, CancellationToken cancellationToken = default)
    {
        Assert.Same(db, context);
        tracker.ContextCalls++;
        return Task.CompletedTask;
    }
}

public sealed class CompositionAndAotTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public CompositionAndAotTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task PlainDbContext_WithUseMajal_RunsConventionsInterceptorsAndContributors()
    {
        var ct = TestContext.Current.CancellationToken;
        var start = new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
        var clock = new ManualClock(start);

        var tracker = new ComposedReactionTracker();

        await using var provider = new ServiceCollection()
            .AddSingleton(tracker)
            .AddMajalEntityFrameworkCoreTestsMajalValueObjects()
            .AddMajalEntityFrameworkCoreTestsDomainEventReactions()
            .AddDbContext<ComposedPlainDbContext>(o => o
                .UseSqlite(_connection)
                .UseMajal(m => m.TimeProvider = clock))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComposedPlainDbContext>();
        await db.Database.EnsureCreatedAsync(ct);

        var order = ComposedOrder.Create("SKU-1", "Initial");
        db.Orders.Add(order);
        await db.SaveChangesAsync(ct);

        Assert.Equal(start, order.CreatedAt);
        Assert.Equal(0u, order.Version);
        Assert.Equal(1, tracker.GenericCalls);
        Assert.Equal(1, tracker.ContextCalls);

        clock.Advance(TimeSpan.FromMinutes(5));
        order.UpdateNotes("Updated");
        await db.SaveChangesAsync(ct);

        Assert.Equal(start.AddMinutes(5), order.UpdatedAt);
        Assert.Equal(1u, order.Version);

        // Soft delete and named query filter
        db.Orders.Remove(order);
        await db.SaveChangesAsync(ct);

        Assert.Empty(await db.Orders.ToListAsync(ct));
        Assert.Single(await db.Orders.IgnoreQueryFilters(MajalQueryFilters.SoftDeleteOnly).ToListAsync(ct));

        // Broken invariant throws before mutating state
        order.UpdateNotes("   ");
        await Assert.ThrowsAsync<DomainException>(() => db.SaveChangesAsync(ct));
    }

    [Fact]
    public async Task MajalDbContext_ImplementsIMajalUnitOfWork()
    {
        var ct = TestContext.Current.CancellationToken;
        var committed = false;

        await using var provider = new ServiceCollection()
            .AddDbContext<TestDbContext>(o => o.UseSqlite(_connection))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        await db.Database.EnsureCreatedAsync(ct);

        IMajalUnitOfWork uow = db;
        db.Notes.Add(new Note { Text = "Hello" });
        uow.AfterCommit(_ =>
        {
            committed = true;
            return Task.CompletedTask;
        });

        await uow.SaveChangesAsync(ct);
        Assert.True(committed);
    }
}
