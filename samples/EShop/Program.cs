using EShop;
using EShop.Billing;
using Microsoft.EntityFrameworkCore;
using Wolverine.Postgresql;

var builder = WebApplication.CreateBuilder(args);
var connection = builder.Configuration.GetConnectionString("Shop") ?? "Data Source=shop.db";

var isPostgres = connection.StartsWith("Host=");

builder.Services.AddDemoAuthentication();
builder.Services.AddMajal(majal =>
{
    // Billing depends on Sales and Sales on Catalog, so they come along.
    majal.Module<BillingModule>()
        .UseEntityFrameworkCore<ShopDb>(db => _ = isPostgres ? db.UseNpgsql(connection) : db.UseSqlite(connection))
        .UseOpenApi();
    // Without it, jobs, subscribers and timeouts run in memory, and a restart forgets those that wait.
    if (isPostgres) majal.UseWolverine(wolverine => wolverine.PersistMessagesWithPostgresql(connection));
});

var app = builder.Build();
await using (var scope = app.Services.CreateAsyncScope())
{
    // A sample keeps no migrations; a real application does.
    await scope.ServiceProvider.GetRequiredService<ShopDb>().Database.EnsureCreatedAsync();
    if (app.Configuration.GetValue<bool>("Shop:Seed")) await Seed.AddAsync(scope.ServiceProvider);
}

app.UseAuthentication();
app.MapMajal("/api");
app.MapOpenApi();
await app.RunAsync();

public partial class Program;
