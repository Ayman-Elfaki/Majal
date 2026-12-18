using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Majal.EntityFrameworkCore.Tests;

[Entity, Auditable, SoftDeletable]
public sealed partial class DxNote
{
    [ScopeKey]
    public Guid TenantId { get; private init; }
    public string Body { get; private set; } = string.Empty;

    public static DxNote Create(Guid tenantId, string body) => new() { TenantId = tenantId, Body = body };
}

[Entity, Translatable]
public sealed partial class DxCaption
{
    public string Text { get; private set; } = string.Empty;

    public static DxCaption Create(string locale, string text) => new() { Locale = locale, Text = text };
}

public sealed class DxMajalContext(DbContextOptions<DxMajalContext> options, IDataScope<Guid> scope, string locale = "en")
    : MajalDbContext(options, locale), IScopedDbContext<Guid>
{
    public IDataScope<Guid> Scope { get; } = scope;
    public DbSet<DxNote> Notes => Set<DxNote>();
    public DbSet<DxCaption> Captions => Set<DxCaption>();
}

public sealed class DxComposedTranslatableContext(DbContextOptions<DxComposedTranslatableContext> options, string locale = "en")
    : DbContext(options), ITranslatableDbContext<string>
{
    public string Locale { get; set; } = locale;
    public DbSet<DxNote> Notes => Set<DxNote>();
    public DbSet<DxCaption> Captions => Set<DxCaption>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.UseMajal(this);
    }
}

public sealed class DeveloperExperienceTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public DeveloperExperienceTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    [Fact]
    public void MajalDbContext_AutoResolvesTimeProviderFromDI_WithoutOverride()
    {
        var now = new DateTimeOffset(2026, 7, 15, 8, 30, 0, TimeSpan.Zero);
        var clock = new ManualClock(now);
        var tenant = Guid.NewGuid();

        using var provider = new ServiceCollection()
            .AddSingleton<TimeProvider>(clock)
            .AddSingleton<IDataScope<Guid>>(DataScope<Guid>.Unrestricted)
            .AddDbContext<DxMajalContext>(o => o.UseSqlite(_connection))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DxMajalContext>();
        db.Database.EnsureCreated();

        var note = DxNote.Create(tenant, "hi");
        db.Notes.Add(note);
        db.SaveChanges();

        Assert.Equal(now, note.CreatedAt);
        Assert.Equal(now, note.UpdatedAt);
    }

    [Fact]
    public void ComposedUseMajal_AutoResolvesTimeProviderFromDI_AndAppliesTranslationFilter()
    {
        var now = new DateTimeOffset(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);
        var clock = new ManualClock(now);

        using var provider = new ServiceCollection()
            .AddSingleton<TimeProvider>(clock)
            .AddDbContext<DxComposedTranslatableContext>(o => o.UseSqlite(_connection).UseMajal())
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DxComposedTranslatableContext>();
        db.Database.EnsureCreated();

        var note = DxNote.Create(Guid.NewGuid(), "stamped");
        db.Notes.Add(note);
        db.Captions.Add(DxCaption.Create("en", "Hello"));
        db.Captions.Add(DxCaption.Create("ar", "مرحبا"));
        db.SaveChanges();

        Assert.Equal(now, note.CreatedAt);
        Assert.Equal(["Hello"], db.Captions.Select(c => c.Text).ToList());
        Assert.Equal(2, db.Captions.AllLocales().Count());
    }

    [Fact]
    public void ConventionOptions_FluentHelpers_ToggleFlagsCleanly()
    {
        var options = new MajalConventionOptions()
            .Disable(MajalConventions.EnumsAsNames | MajalConventions.TableNaming);
        Assert.False(options.Uses(MajalConventions.EnumsAsNames));
        Assert.False(options.Uses(MajalConventions.TableNaming));
        Assert.True(options.Uses(MajalConventions.Model));

        options.Enable(MajalConventions.EnumsAsNames);
        Assert.True(options.Uses(MajalConventions.EnumsAsNames));

        options.UseOnly(MajalConventions.Model | MajalConventions.VersionToken);
        Assert.True(options.Uses(MajalConventions.Model));
        Assert.True(options.Uses(MajalConventions.VersionToken));
        Assert.False(options.Uses(MajalConventions.SoftDeleteFilter));
    }

    [Fact]
    public async Task QueryFilterExtensions_AndTryGetOwnedAsync_WorkTogether()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();

        using var provider = new ServiceCollection()
            .AddSingleton<IDataScope<Guid>>(DataScope<Guid>.To(tenantA))
            .AddDbContext<DxMajalContext>(o => o.UseSqlite(_connection))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DxMajalContext>();
        await db.Database.EnsureCreatedAsync(ct);

        var activeA = DxNote.Create(tenantA, "active-A");
        var activeB = DxNote.Create(tenantB, "active-B");
        var deletedA = DxNote.Create(tenantA, "deleted-A");
        var deletedB = DxNote.Create(tenantB, "deleted-B");
        deletedA.Delete(DateTimeOffset.UtcNow);
        deletedB.Delete(DateTimeOffset.UtcNow);

        db.Notes.AddRange(activeA, deletedA);
        await db.SaveChangesAsync(ct);

        // Insert out-of-scope rows with an unrestricted context to test AllScopes / IgnoreMajalFilters.
        var unrestrictedOptions = new DbContextOptionsBuilder<DxMajalContext>().UseSqlite(_connection).Options;
        await using (var admin = new DxMajalContext(unrestrictedOptions, DataScope<Guid>.Unrestricted))
        {
            admin.Notes.AddRange(activeB, deletedB);
            admin.Captions.Add(DxCaption.Create("ar", "مرحبا"));
            await admin.SaveChangesAsync(ct);
        }

        Assert.Equal(["active-A"], await db.Notes.Select(n => n.Body).ToListAsync(ct));
        Assert.Equal(["active-A", "deleted-A"], await db.Notes.IncludeDeleted().OrderBy(n => n.Body).Select(n => n.Body).ToListAsync(ct));
        Assert.Equal(["deleted-A"], await db.Notes.OnlyDeleted().Select(n => n.Body).ToListAsync(ct));
        Assert.Equal(4, await db.Notes.IgnoreMajalFilters().CountAsync(ct));
        Assert.Equal(["active-A", "active-B"], await db.Notes.AllScopes().OrderBy(n => n.Body).Select(n => n.Body).ToListAsync(ct));
        Assert.Equal(["مرحبا"], await db.Captions.AllLocales().Select(c => c.Text).ToListAsync(ct));

        var ownedOk = await db.Notes.TryGetOwnedAsync(tenantA, activeA.Id, ct);
        Assert.True(ownedOk.Succeeded);
        Assert.Equal(activeA.Id, ownedOk.GetValueOrThrow().Id);

        var ownedMiss = await db.Notes.TryGetOwnedAsync(tenantB, activeA.Id, ct);
        Assert.True(ownedMiss.Failed);
        Assert.IsType<NotFoundError>(ownedMiss.Value);
    }

    [Fact]
    public async Task MajalExceptionHandler_MapsBuiltInAndCustomExceptions()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var provider = new ServiceCollection()
            .AddLogging()
            .AddMajal(m => m.AddExceptionHandler(o =>
                o.Map<InvalidOperationException>(ex => ex.Message == "custom"
                    ? new MajalProblem(StatusCodes.Status418ImATeapot, "custom_teapot", ex.Message, new { x = 1 })
                    : null)))
            .BuildServiceProvider();

        var handler = provider.GetRequiredService<Microsoft.AspNetCore.Diagnostics.IExceptionHandler>();

        async Task<(int Status, string? Code, string? Title)> Run(Exception ex)
        {
            var context = new DefaultHttpContext();
            var body = new MemoryStream();
            context.Response.Body = body;
            context.RequestServices = provider;

            var handled = await handler.TryHandleAsync(context, ex, ct);
            Assert.True(handled);
            body.Position = 0;
            using var doc = await JsonDocument.ParseAsync(body, cancellationToken: ct);
            return (
                context.Response.StatusCode,
                doc.RootElement.GetProperty("code").GetString(),
                doc.RootElement.GetProperty("title").GetString());
        }

        Assert.Equal((404, "not_found"), await StatusAndCode(new NotFoundException("Order", 42)));
        Assert.Equal((409, "dup"), await StatusAndCode(new ConflictException("Duplicate", "dup")));
        Assert.Equal((403, "out_of_scope"), await StatusAndCode(new ScopeViolationException("Denied")));
        Assert.Equal((422, "bad_rule"), await StatusAndCode(new DomainException("Broken", "bad_rule")));
        Assert.Equal((409, "concurrency"), await StatusAndCode(new DbUpdateConcurrencyException("Stale")));
        Assert.Equal((418, "custom_teapot"), await StatusAndCode(new InvalidOperationException("custom")));

        var unhandled = new DefaultHttpContext { RequestServices = provider };
        Assert.False(await handler.TryHandleAsync(unhandled, new InvalidOperationException("other"), ct));

        async Task<(int Status, string? Code)> StatusAndCode(Exception ex)
        {
            var (status, code, _) = await Run(ex);
            return (status, code);
        }
    }

    [Fact]
    public async Task OutcomeToHttpResult_MatchesExceptionHandlerResponses()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var provider = new ServiceCollection()
            .AddLogging()
            .AddProblemDetails()
            .BuildServiceProvider();

        async Task<(int Status, string Body)> Execute(IResult result)
        {
            var context = new DefaultHttpContext { RequestServices = provider };
            var stream = new MemoryStream();
            context.Response.Body = stream;
            await result.ExecuteAsync(context);
            stream.Position = 0;
            return (context.Response.StatusCode, await new StreamReader(stream).ReadToEndAsync(ct));
        }

        var (okStatus, okBody) = await Execute(new Outcome<string>("hello").ToHttpResult());
        Assert.Equal(200, okStatus);
        Assert.Contains("hello", okBody);

        var (createdStatus, _) = await Execute(new Outcome<int>(5).ToHttpResult(v => Results.StatusCode(201)));
        Assert.Equal(201, createdStatus);

        var (ruleStatus, ruleBody) = await Execute(new Outcome<int>(new DomainError("bad", "Broken")).ToHttpResult());
        Assert.Equal(422, ruleStatus);
        Assert.Contains("\"code\":\"bad\"", ruleBody);

        var (conflictStatus, conflictBody) = await Execute(new Outcome<int>(new DomainError("dup", "Dup", DomainErrorKind.Conflict)).ToHttpResult());
        Assert.Equal(409, conflictStatus);
        Assert.Contains("\"code\":\"dup\"", conflictBody);

        var (forbiddenStatus, forbiddenBody) = await Execute(new Outcome<int>(new DomainError("nope", "Nope", DomainErrorKind.Forbidden)).ToHttpResult());
        Assert.Equal(403, forbiddenStatus);
        Assert.Contains("\"code\":\"nope\"", forbiddenBody);

        var (missingStatus, missingBody) = await Execute(new Outcome<int>(new NotFoundError("Order", 9)).ToHttpResult());
        Assert.Equal(404, missingStatus);
        Assert.Contains("\"code\":\"not_found\"", missingBody);
    }
}
