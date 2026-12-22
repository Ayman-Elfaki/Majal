using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Testcontainers.PostgreSql;
using Wolverine;
using Wolverine.Postgresql;
using Wolverine.Sqlite;

namespace Majal.FunctionalTests.Depot;

/// <summary>A database, and hosts of the depot on it.</summary>
public abstract class DepotServer : IAsyncLifetime
{
    public virtual ValueTask InitializeAsync() => ValueTask.CompletedTask;

    /// <summary>The name of a database that nobody uses yet.</summary>
    public string NewDatabase() => $"depot_{Guid.NewGuid():N}";

    protected abstract void Use(DbContextOptionsBuilder db, string database);

    protected abstract void Run(MajalBuilder majal, string database, Action<WolverineOptions>? configure);

    public async Task<DepotApp> StartAsync(string database, Action<WolverineOptions>? configure = null, TimeProvider? clock = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer(server => server.PreserveExecutionContext = true);
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<Trouble>();
        if (clock is not null) builder.Services.AddSingleton(clock);
        builder.Services.AddMajal(majal =>
        {
            majal.Module<DepotModule>().UseEntityFrameworkCore<DepotDb>(db => Use(db, database)).Behavior<FailsAfterwards>()
                .RetryAfter(TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(200));
            Run(majal, database, configure);
        });
        var publish = builder.Services.Last(s => s.ServiceType == typeof(IOutbox));
        builder.Services.AddScoped<IOutbox>(services => new Forgetful(
            (IOutbox)(publish.ImplementationFactory?.Invoke(services) ?? ActivatorUtilities.CreateInstance(services, publish.ImplementationType!)), services.GetRequiredService<Trouble>()));
        var app = builder.Build();
        app.MapMajal();
        await using (var scope = app.Services.CreateAsyncScope()) await scope.ServiceProvider.GetRequiredService<DepotDb>().Database.EnsureCreatedAsync();
        await app.StartAsync();
        return new DepotApp(app);
    }

    public virtual ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private sealed class Forgetful(IOutbox inner, Trouble trouble) : IOutbox
    {
        public void Add(BackgroundWork work) => inner.Add(work);

        public Task PublishAsync() => trouble.ForgetsToPublish ? Task.CompletedTask : inner.PublishAsync();
    }
}

public sealed class DepotApp(WebApplication app) : IAsyncDisposable
{
    public IServiceProvider Services => app.Services;

    public HttpClient Client { get; } = app.GetTestClient();

    public Trouble Trouble => Services.GetRequiredService<Trouble>();

    public async Task<string[]> NotesAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IQueryable<NoteRow>>().Select(n => n.Text).ToArrayAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>The states of the workflows that look after shipments, by shipment.</summary>
    public async Task<string?> TrackingAsync(Guid shipment)
    {
        await using var scope = Services.CreateAsyncScope();
        var id = ShipmentId.Create(shipment);
        return await scope.ServiceProvider.GetRequiredService<IQueryable<TrackingRow>>().Where(t => t.Id == id).Select(t => t.State).FirstOrDefaultAsync(TestContext.Current.CancellationToken);
    }

    public Task UntilTrackedAsync(Guid shipment, string state) => UntilAsync(async () => await TrackingAsync(shipment) == state, $"the shipment to be {state}");

    public Task UntilNotedAsync(string text) => UntilAsync(async () => (await NotesAsync()).Contains(text), $"the note '{text}'");

    public async Task UntilAsync(Func<Task<bool>> isSo, string what, int seconds = 30)
    {
        var end = DateTimeOffset.UtcNow.AddSeconds(seconds);
        while (!await isSo())
        {
            if (DateTimeOffset.UtcNow > end) Assert.Fail($"Waited {seconds} seconds for {what}. Notes: {string.Join(" | ", await NotesAsync())}");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await app.StopAsync();
        await app.DisposeAsync();
    }
}

public abstract class SqliteServer : DepotServer
{
    private readonly string _folder = Directory.CreateTempSubdirectory("majal-").FullName;

    protected string ConnectionString(string database) => $"Data Source={Path.Combine(_folder, database)}.db";

    protected override void Use(DbContextOptionsBuilder db, string database) => db.UseSqlite(ConnectionString(database));

    public override ValueTask DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
        return ValueTask.CompletedTask;
    }
}

public sealed class InMemoryServer : SqliteServer
{
    protected override void Run(MajalBuilder majal, string database, Action<WolverineOptions>? configure)
    {
    }
}

public sealed class WolverineSqliteServer : SqliteServer
{
    protected override void Run(MajalBuilder majal, string database, Action<WolverineOptions>? configure) => majal.UseWolverine(options =>
    {
        options.PersistMessagesWithSqlite(ConnectionString(database));
        options.Durability.Mode = DurabilityMode.Solo;
        options.Durability.ScheduledJobPollingTime = TimeSpan.FromMilliseconds(500);
        configure?.Invoke(options);
    });
}

public sealed class WolverinePostgresServer : DepotServer
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").WithCommand("-c", "max_connections=300").Build();

    private string ConnectionString(string database) => $"{_container.GetConnectionString().Replace("Database=postgres", $"Database={database}")};Maximum Pool Size=20";

    // Aspire turns retries on as well, and then a transaction has to run inside the strategy.
    protected override void Use(DbContextOptionsBuilder db, string database) => db.UseNpgsql(ConnectionString(database), npgsql => npgsql.EnableRetryOnFailure());

    protected override void Run(MajalBuilder majal, string database, Action<WolverineOptions>? configure) => majal.UseWolverine(options =>
    {
        options.PersistMessagesWithPostgresql(ConnectionString(database));
        options.Durability.Mode = DurabilityMode.Solo;
        options.Durability.ScheduledJobPollingTime = TimeSpan.FromMilliseconds(500);
        configure?.Invoke(options);
    });

    public override async ValueTask InitializeAsync() => await _container.StartAsync();

    public override async ValueTask DisposeAsync() => await _container.DisposeAsync();
}
