using EShop;
using EShop.Sales;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var connection = builder.Configuration.GetConnectionString("Shop") ?? "Data Source=shop.db";

builder.Services.AddDemoAuthentication();
builder.Services.AddMajal(majal => majal
    .Module<SalesModule>()
    .UseEntityFrameworkCore<ShopDb>(db => _ = connection.StartsWith("Host=") ? db.UseNpgsql(connection) : db.UseSqlite(connection))
    .UseOpenApi());

var app = builder.Build();
await using (var scope = app.Services.CreateAsyncScope())
{
    // A sample keeps no migrations; a real application does.
    await scope.ServiceProvider.GetRequiredService<ShopDb>().Database.EnsureCreatedAsync();
}

app.UseAuthentication();
app.MapMajal("/api");
app.MapOpenApi();
await app.RunAsync();

public partial class Program;
