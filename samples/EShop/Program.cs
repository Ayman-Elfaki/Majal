using System.Text.Json.Serialization;
using EShop.Persistence;
using EShop.Services;
using FluentValidation;
using JasperFx;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using Wolverine;
using Wolverine.Http;
using Wolverine.Http.FluentValidation;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddScoped<ILocaleProvider<string>, HttpLocaleProvider>();
builder.Services.AddScoped<IDataScope<Guid>, HttpDataScope>();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<InMemoryCacheInvalidator>();
builder.Services.AddSingleton<ICacheInvalidator>(sp => sp.GetRequiredService<InMemoryCacheInvalidator>());

builder.Services.AddDataProtection();
builder.Services.AddHttpContextAccessor();

// Unified Majal registration: generated assembly conventions + reactions, Data Protection,
// read-only GET/HEAD/OPTIONS requests, single-context-per-scope guard, and ProblemDetails exception mapping.
builder.Services.AddMajal(majal => majal
    .AddEShop()
    .AddDataProtection()
    .AddReadOnlyRequests()
    .AddContextGuard()
    .AddExceptionHandler(options => options.Map<DbUpdateException>(ex =>
        ex.InnerException is SqliteException { SqliteExtendedErrorCode: 2067 } // SQLITE_CONSTRAINT_UNIQUE
            ? new MajalProblem(StatusCodes.Status409Conflict, "duplicate", ex.Message)
            : null)));

builder.Services.AddDbContext<EShopDbContext>(option =>
{
    var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

    // SQLite opens the database file but won't create a missing containing directory.
    var dataSource = new SqliteConnectionStringBuilder(connectionString).DataSource;
    var directory = Path.GetDirectoryName(dataSource);
    if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

    option.UseSqlite(connectionString);
});

builder.Host.UseWolverine(options =>
{
    options.Policies.AutoApplyTransactions();
    options.Policies.UseDurableLocalQueues();
    options.Discovery.IncludeAssembly(typeof(EShopDbContext).Assembly);
    options.CodeGeneration.AlwaysUseServiceLocationFor<DbContextOptions<EShopDbContext>>();
});

builder.Services.AddWolverineHttp();

builder.Services.AddValidatorsFromAssemblyContaining<EShopDbContext>();

builder.Services.AddValidation();

builder.Services.AddEndpointsApiExplorer();

builder.Services.AddOpenApi();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var app = builder.Build();

app.UseExceptionHandler();

using (var scope = app.Services.CreateScope())
{
    await scope.ServiceProvider.GetRequiredService<EShopDbContext>().Database.MigrateAsync();
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapWolverineEndpoints(opt => { opt.UseFluentValidationProblemDetailMiddleware(); });

if (app.Environment.IsEnvironment("Testing"))
{
    await app.RunAsync();
    return 0;
}

return await app.RunJasperFxCommands(args);

public partial class Program { }
