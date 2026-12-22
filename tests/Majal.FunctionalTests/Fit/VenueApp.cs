using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Majal.FunctionalTests.Fit;

/// <summary>A host for the venue module. The header <c>X-User</c> says who calls: <c>name;role=manager;branch=...</c>.</summary>
public abstract class VenueApp : IAsyncLifetime
{
    private WebApplication? _app;

    public IServiceProvider Services => _app!.Services;

    public HttpClient Anonymous => _app!.GetTestClient();

    protected abstract void Use(DbContextOptionsBuilder db);

    public HttpClient As(string name, params (string Type, string Value)[] claims)
    {
        var client = _app!.GetTestClient();
        client.DefaultRequestHeaders.Add("X-User", string.Join(';', claims.Select(c => $"{c.Type}={c.Value}").Prepend(name)));
        return client;
    }

    public static ClaimsPrincipal User(string header)
    {
        var parts = header.Split(';');
        return new ClaimsPrincipal(new ClaimsIdentity(
            parts.Skip(1).Select(p => p.Split('=')).Select(p => new Claim(p[0] == "role" ? ClaimTypes.Role : p[0], p[1])).Prepend(new Claim(ClaimTypes.NameIdentifier, parts[0])), "Test"));
    }

    public virtual async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddScoped<IScope<BranchId>, StaffBranches>();
        builder.Services.AddMajal(majal => majal.Module<VenueModule>().UseEntityFrameworkCore<VenueDb>(Use).UseOpenApi());
        _app = builder.Build();
        _app.Use((http, next) =>
        {
            if (http.Request.Headers["X-User"] is [{ } user]) http.User = User(user);
            return next(http);
        });
        _app.MapMajal();
        _app.MapOpenApi();
        // One that is not a slice, to see that both are described.
        _app.MapGet("/health", () => "ok");
        await AsSystem(services => services.GetRequiredService<VenueDb>().Database.EnsureCreatedAsync());
        await _app.StartAsync();
    }

    /// <summary>Runs work as the application, in a unit of work of its own.</summary>
    public Task<T> AsSystem<T>(Func<IServiceProvider, Task<T>> work) => RunAsync(services => services.ActAsSystem(), work);

    public Task<T> AsUser<T>(string user, Func<IServiceProvider, Task<T>> work) => RunAsync(services => services.ActAs(User(user)), work);

    private async Task<T> RunAsync<T>(Action<IServiceProvider> start, Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = Services.CreateAsyncScope();
        start(scope.ServiceProvider);
        return await work(scope.ServiceProvider);
    }

    public virtual async ValueTask DisposeAsync()
    {
        if (_app is not null) await _app.DisposeAsync();
    }
}

public sealed class SqliteVenue : VenueApp
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"majal-{Guid.NewGuid():N}.db");

    protected override void Use(DbContextOptionsBuilder db) => db.UseSqlite($"Data Source={_file}");

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_file);
    }
}

public sealed class PostgresVenue : VenueApp
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").Build();

    protected override void Use(DbContextOptionsBuilder db) => db.UseNpgsql(_container.GetConnectionString());

    public override async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await base.InitializeAsync();
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _container.DisposeAsync();
    }
}

public sealed class SqliteFitTests(SqliteVenue venue) : FitTests(venue), IClassFixture<SqliteVenue>;

public sealed class PostgresFitTests(PostgresVenue venue) : FitTests(venue), IClassFixture<PostgresVenue>;

public sealed class SqlitePagingTests(SqliteVenue venue) : PagingTests(venue), IClassFixture<SqliteVenue>;

public sealed class PostgresPagingTests(PostgresVenue venue) : PagingTests(venue), IClassFixture<PostgresVenue>;
