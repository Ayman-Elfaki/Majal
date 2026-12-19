using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Majal.EntityFrameworkCore.Tests;

[Aggregate]
[Auditable]
[SoftDeletable]
public partial class PipelineItem
{
    public string Name { get; set; } = string.Empty;

    public bool FailInvariant { get; set; }

    public static PipelineItem Create(string name) => new() { Name = name };

    public void MarkTouched() => Touch();

    partial void EnsureInvariants()
    {
        if (FailInvariant)
            Guard.Against(true, "Invariant failed.", "pipeline_invariant_failed");
    }
}

public sealed class PipelineDbContext(DbContextOptions<PipelineDbContext> options) : DbContext(options)
{
    public DbSet<PipelineItem> Items => Set<PipelineItem>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.UseMajal(this);
    }
}

public sealed class SavePipelineTests : IDisposable
{
    private readonly SqliteConnection _connection;

    public SavePipelineTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
    }

    public void Dispose() => _connection.Dispose();

    [Fact]
    public void CustomSaveRules_ExecuteInConfiguredOrder()
    {
        var log = new List<string>();
        var options = new DbContextOptionsBuilder<PipelineDbContext>()
            .UseSqlite(_connection)
            .UseMajal(m => m
                .AddSaveRule(new RecordingRule(MajalSaveRuleOrder.Custom + 10, "after_custom", log))
                .AddSaveRule(new RecordingRule(MajalSaveRuleOrder.Scopes - 10, "before_scopes", log))
                .AddSaveRule(new RecordingRule(MajalSaveRuleOrder.Auditing + 10, "between_audit_and_version", log)))
            .Options;

        using var db = new PipelineDbContext(options);
        db.Database.EnsureCreated();

        db.Items.Add(PipelineItem.Create("Widget"));
        db.SaveChanges();

        Assert.Equal(["before_scopes", "between_audit_and_version", "after_custom"], log);

        var interceptor = options.FindExtension<CoreOptionsExtension>()!.Interceptors!
            .OfType<MajalSaveChangesInterceptor>()
            .Single();
        var orders = interceptor.Rules.Select(r => r.Order).ToList();
        Assert.Equal(orders.OrderBy(o => o).ToList(), orders);
    }

    [Fact]
    public void UseBare_WithAuditingOnly_StampsTimestampsWithoutSoftDeleteOrVersioningOrFilter()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        var options = new DbContextOptionsBuilder<PipelineDbContext>()
            .UseSqlite(_connection)
            .UseMajal(m => m
                .UseBare()
                .UseClock(clock)
                .UseAuditing())
            .Options;

        using var db = new PipelineDbContext(options);
        db.Database.EnsureCreated();

        var item = PipelineItem.Create("BareItem");
        db.Items.Add(item);
        db.SaveChanges();

        Assert.Equal(clock.Now, item.CreatedAt);
        Assert.Equal(clock.Now, item.UpdatedAt);

        clock.Now = clock.Now.AddMinutes(5);
        item.Name = "BareItemUpdated";
        db.SaveChanges();

        Assert.Equal(clock.Now, item.UpdatedAt);
        Assert.Equal(0u, item.Version);

        db.Items.Remove(item);
        db.SaveChanges();

        Assert.Null(db.Items.SingleOrDefault(i => i.Id == item.Id));
        Assert.Empty(db.Items.IncludeDeleted().ToList());
    }

    [Fact]
    public void UseSoftDeleteFalse_DisablesBothSaveRuleAndQueryFilter()
    {
        var options = new DbContextOptionsBuilder<PipelineDbContext>()
            .UseSqlite(_connection)
            .UseMajal(m => m.UseSoftDelete(false))
            .Options;

        using var db = new PipelineDbContext(options);
        db.Database.EnsureCreated();

        var item = PipelineItem.Create("HardDeleteMe");
        db.Items.Add(item);
        db.SaveChanges();

        db.Items.Remove(item);
        db.SaveChanges();

        Assert.Empty(db.Items.ToList());
        var entityType = db.Model.FindEntityType(typeof(PipelineItem))!;
        Assert.Empty(entityType.GetDeclaredQueryFilters());
    }

    [Fact]
    public void UseDomainEventsFalse_SkipsDomainEventInterceptor()
    {
        var options = new DbContextOptionsBuilder<PipelineDbContext>()
            .UseSqlite(_connection)
            .UseMajal(m => m.UseDomainEvents(false))
            .Options;

        var interceptors = options.FindExtension<CoreOptionsExtension>()!.Interceptors!;
        Assert.DoesNotContain(interceptors, i => i is MajalDomainEventInterceptor);
        Assert.Contains(interceptors, i => i is MajalSaveChangesInterceptor);
    }

    [Fact]
    public void FailingRule_PreservesVersionModifiedOnTouchedUnchangedRoot()
    {
        var options = new DbContextOptionsBuilder<PipelineDbContext>()
            .UseSqlite(_connection)
            .UseMajal(m => m.AddSaveRule(new FailingRule()))
            .Options;

        using var db = new PipelineDbContext(options);
        db.Database.EnsureCreated();

        var item = PipelineItem.Create("RetryMe");
        db.Items.Add(item);
        db.SaveChanges();

        item.MarkTouched();
        Assert.Equal(EntityState.Unchanged, db.Entry(item).State);

        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
        Assert.True(db.Entry(item).Property(nameof(IAggregate.Version)).IsModified);
    }

    private sealed class RecordingRule(int order, string label, List<string> log) : IMajalSaveRule
    {
        public int Order { get; } = order;

        public void Apply(MajalSaveContext context) => log.Add(label);
    }

    private sealed class FailingRule : IMajalSaveRule
    {
        public int Order => MajalSaveRuleOrder.Invariants + 10;

        public void Apply(MajalSaveContext context)
        {
            if (context.Entries.Any(e => e.State == EntityState.Unchanged && context.IsTouched(e.Entity)))
                throw new InvalidOperationException("Boom");
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
