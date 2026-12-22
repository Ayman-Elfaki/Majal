using EShop.Catalog;
using EShop.Shared;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Majal.FunctionalTests;

/// <summary>The sample shop on a database of its own, with ABC-1 for 10 and ABC-2 for 5 on the shelf.</summary>
public abstract class ShopApp : WebApplicationFactory<Program>, IAsyncLifetime
{
    public abstract string ConnectionString { get; }

    /// <summary>Another database on the same server.</summary>
    public abstract string OtherConnectionString { get; }

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseSetting("ConnectionStrings:Shop", ConnectionString);

    public virtual async ValueTask InitializeAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        scope.ServiceProvider.ActAsSystem();
        var (sku, other, many) = (Sku.Create("ABC-1"), Sku.Create("ABC-2"), Quantity.Create(999));
        var product = Product.Create(ProductName.Create("Goods"))
            .Then(p => p.AddVariant(sku, ProductName.Create("One"), Money.Create(10m)))
            .Then(p => p.AddVariant(other, ProductName.Create("Two"), Money.Create(5m)))
            .Then(p => p.Receive(sku, many, DateTimeOffset.UtcNow)).Then(p => p.Receive(other, many, DateTimeOffset.UtcNow));
        scope.ServiceProvider.GetRequiredService<IRepository<Product, ProductId>>().Save(product).StateOrThrow();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync());
    }
}

public static class ShopClients
{
    /// <summary>The customer that the tests order as.</summary>
    public static readonly Guid Customer = Guid.Parse("0199a000-0000-7000-8000-000000000001");

    /// <summary>A client that says who it is; nobody without a role.</summary>
    public static HttpClient ClientOf(this WebApplicationFactory<Program> app, string? role, Guid? user = null)
    {
        var client = app.CreateClient();
        if (role is null) return client;
        client.DefaultRequestHeaders.Add("X-Demo-Role", role);
        if (role == "customer" || user is not null) client.DefaultRequestHeaders.Add("X-Demo-User", (user ?? Customer).ToString());
        return client;
    }
}

public sealed class SqliteShop : ShopApp
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"majal-{Guid.NewGuid():N}.db");

    public override string ConnectionString => $"Data Source={_file}";

    public override string OtherConnectionString => $"Data Source={_file}.other";

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_file);
        File.Delete(_file + ".other");
    }
}

public sealed class PostgresShop : ShopApp
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").WithDatabase("shop").Build();

    public override string ConnectionString => _container.GetConnectionString();

    public override string OtherConnectionString => ConnectionString.Replace("Database=shop", "Database=other");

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

public sealed class SqliteOrderApiTests(SqliteShop shop) : OrderApiTests(shop), IClassFixture<SqliteShop>;

public sealed class PostgresOrderApiTests(PostgresShop shop) : OrderApiTests(shop), IClassFixture<PostgresShop>;

public sealed class SqlitePersistenceTests(SqliteShop shop) : PersistenceTests(shop), IClassFixture<SqliteShop>;

public sealed class PostgresPersistenceTests(PostgresShop shop) : PersistenceTests(shop), IClassFixture<PostgresShop>;

public sealed class SqliteStorageTests(SqliteShop shop) : StorageTests(shop), IClassFixture<SqliteShop>;

public sealed class PostgresStorageTests(PostgresShop shop) : StorageTests(shop), IClassFixture<PostgresShop>;
