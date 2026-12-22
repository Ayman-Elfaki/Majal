using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Testcontainers.PostgreSql;

namespace Majal.FunctionalTests;

/// <summary>The sample shop on a database of its own.</summary>
public abstract class ShopApp : WebApplicationFactory<Program>, IAsyncLifetime
{
    protected abstract string ConnectionString { get; }

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseSetting("ConnectionStrings:Shop", ConnectionString);

    public virtual ValueTask InitializeAsync() => ValueTask.CompletedTask;
}

public sealed class SqliteShop : ShopApp
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"majal-{Guid.NewGuid():N}.db");

    protected override string ConnectionString => $"Data Source={_file}";

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_file);
    }
}

public sealed class PostgresShop : ShopApp
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").WithDatabase("shop").Build();

    protected override string ConnectionString => _container.GetConnectionString();

    public override async ValueTask InitializeAsync() => await _container.StartAsync();

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _container.DisposeAsync();
    }
}

public sealed class SqliteOrderApiTests(SqliteShop shop) : OrderApiTests(shop), IClassFixture<SqliteShop>;

public sealed class PostgresOrderApiTests(PostgresShop shop) : OrderApiTests(shop), IClassFixture<PostgresShop>;

public sealed class SqlitePersistenceTests(SqliteShop shop) : PersistenceTests(shop), IClassFixture<SqliteShop>;

public sealed class PostgresPersistenceTests(PostgresShop shop) : PersistenceTests(shop), IClassFixture<PostgresShop>;
