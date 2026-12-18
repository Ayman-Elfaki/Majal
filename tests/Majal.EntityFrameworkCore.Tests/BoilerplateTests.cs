using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Majal.EntityFrameworkCore.Tests;

[Entity, SoftDeletable]
public sealed partial class Hub
{
    public string Name { get; private set; } = string.Empty;

    public static Hub Named(string name) => new() { Name = name };
}

[Entity]
public sealed partial class Dock
{
    public string Code { get; private set; } = string.Empty;

    public static Dock Coded(string code) => new() { Code = code };
}

[Entity, Sortable]
public sealed partial class Route
{
    [ScopeKey] public Guid RegionId { get; private set; }

    [References<Hub>] public Guid HubId { get; private set; }

    [References<Hub>] public Guid? BackupHubId { get; private set; }

    [References(typeof(Dock), Indexed = false)] public Guid? DockId { get; private set; }

    [References<Dock>] public List<Guid> StopIds { get; private set; } = [];

    public LocalizedText Title { get; private set; } = null!;

    public Localized<string?> Notes { get; private set; } = Localized<string?>.Empty;

    public LocalizedText Banner { get; private set; } = null!;

    public LocalizedText? Hidden { get; private set; }

    public static Route Plan(Guid region, Guid hub, LocalizedText title, Guid? backup = null, Guid? dock = null, params Guid[] stops) =>
        new()
        {
            RegionId = region, HubId = hub, BackupHubId = backup, DockId = dock, StopIds = [.. stops], Title = title,
            Banner = title,
        };
}

public sealed record Band(int From, int To, decimal Price);

[Entity]
public sealed partial class TariffNote
{
    public string Text { get; private set; } = string.Empty;

    public static TariffNote Of(string text) => new() { Text = text };
}

[Entity, Aggregate]
public sealed partial class Tariff
{
    [Encapsulated] public partial IReadOnlyList<Band> Bands { get; }

    [Encapsulated] public partial IReadOnlyList<Guid> ZoneIds { get; }

    [Encapsulated] public partial IReadOnlySet<string> Tags { get; }

    [Encapsulated] public partial IReadOnlyList<TariffNote> Notes { get; }

    public static Tariff Create() => new();

    public void AddBand(int from, int to, decimal price) => _bands.Add(new Band(from, to, price));

    public void RemoveFirstBand() => _bands.RemoveAt(0);

    public void Cover(Guid zone) => _zoneIds.Add(zone);

    public void Tag(string tag) => _tags.Add(tag);

    public void Note(string text) => _notes.Add(TariffNote.Of(text));
}

[Entity, DatabaseSchema("billing")]
public sealed partial class InvoiceLineCategory
{
    public static InvoiceLineCategory Create() => new();
}

[Entity]
public sealed partial class TaxBox
{
    public static TaxBox Create() => new();
}

[Entity]
public sealed partial class Fee
{
    public static Fee Create() => new();
}

public sealed class NamingContext(DbContextOptions<NamingContext> options) : MajalDbContext(options)
{
    public DbSet<InvoiceLineCategory> Categories => Set<InvoiceLineCategory>();

    public DbSet<TaxBox> Boxes => Set<TaxBox>();

    public DbSet<Fee> Fees => Set<Fee>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.Conventions.Remove(typeof(TableNamingConvention));
        configurationBuilder.Conventions.Add(_ => new TableNamingConvention(new TableNamingOptions { Fallback = new TableNamingAttribute() }));
    }

    protected override void OnModelCreating(ModelBuilder builder) => builder.Entity<Fee>().ToTable("charges");
}

public sealed record EditTariff(uint? ExpectedVersion);

public class RouteContext(DbContextOptions options, IDataScope<Guid> scope)
    : MajalDbContext(options), IScopedDbContext<Guid>
{
    public DbSet<Route> Routes => Set<Route>();

    public DbSet<Hub> Hubs => Set<Hub>();

    public DbSet<Dock> Docks => Set<Dock>();

    public DbSet<Tariff> Tariffs => Set<Tariff>();

    public IDataScope<Guid> Scope { get; } = scope;

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<Route>(route =>
        {
            route.Property(r => r.StopIds).HasJsonConversion();
            route.HasIndex(r => new { r.BackupHubId, r.RegionId });          // already starts with BackupHubId
            route.ComplexProperty(r => r.Banner);                              // explicit: separate columns
            route.Ignore(r => r.Hidden);
        });
    }
}

public sealed class AppError(string message, string code) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>A context that throws the application's own exception for a missing reference.</summary>
public sealed class AppErrorRouteContext(DbContextOptions options) : RouteContext(options, DataScope<Guid>.Unrestricted), IMissingReferenceErrors
{
    public Exception MissingReference(MissingReference missing) =>
        new AppError($"No such {missing.Reference.EntityType.Name}.", missing.Reference.EntityType.Name.ToLowerInvariant() + "_not_found");
}

public sealed class BoilerplateTests : IDisposable
{
    private static readonly Guid North = Guid.CreateVersion7();

    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public BoilerplateTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    private RouteContext Routes(IDataScope<Guid>? scope = null)
    {
        var db = new RouteContext(
            new DbContextOptionsBuilder<RouteContext>().UseSqlite(_connection).Options, scope ?? DataScope<Guid>.Unrestricted);
        db.Database.EnsureCreated();
        return db;
    }

    // LocalizedText mapped as JSON by convention

    [Fact]
    public void LocalizedValues_AreJsonColumnsNamedAfterTheProperty_UnlessConfigured()
    {
        using var db = Routes();
        var route = db.Model.FindEntityType(typeof(Route))!;

        Assert.Equal("Title", route.FindComplexProperty(nameof(Route.Title))!.ComplexType.GetContainerColumnName());
        Assert.Equal("Notes", route.FindComplexProperty(nameof(Route.Notes))!.ComplexType.GetContainerColumnName());
        Assert.Null(route.FindComplexProperty(nameof(Route.Banner))!.ComplexType.GetContainerColumnName());
        Assert.Null(route.FindComplexProperty(nameof(Route.Hidden)));
        Assert.Null(db.Model.FindEntityType(typeof(LocalizedText)));
    }

    [Fact]
    public void LocalizedValues_LeaveNoMarkerInTheModelMigrationsSnapshot()
    {
        using var db = Routes();
        var model = db.GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>().Model;

        var annotations = model.GetEntityTypes()
            .SelectMany(e => e.GetComplexProperties())
            .SelectMany(Annotations)
            .Select(a => a.Name)
            .ToList();

        Assert.NotEmpty(annotations);
        Assert.DoesNotContain(annotations, name => name.StartsWith("Majal:", StringComparison.Ordinal));

        static IEnumerable<Microsoft.EntityFrameworkCore.Infrastructure.IAnnotation> Annotations(
            Microsoft.EntityFrameworkCore.Metadata.IComplexProperty complex) =>
            complex.GetAnnotations()
                .Concat(complex.ComplexType.GetAnnotations())
                .Concat(complex.ComplexType.GetComplexProperties().SelectMany(Annotations));
    }

    [Fact]
    public void LocalizedValues_RoundTrip()
    {
        var hub = Hub.Named("Main");
        using (var db = Routes())
        {
            db.Hubs.Add(hub);
            db.Routes.Add(Route.Plan(North, hub.Id, new LocalizedText("Coast", "الساحل")));
            db.SaveChanges();
        }

        using var read = Routes();
        var route = read.Routes.Single();
        Assert.Equal("الساحل", route.Title.Ar);
        Assert.Equal("Coast", route.Banner.En);
        var json = read.Database.SqlQueryRaw<string>("SELECT Title AS Value FROM Routes").Single();
        Assert.Contains("\"En\":\"Coast\"", json);
    }

    // Inferred indexes

    [Fact]
    public void ScopeKeys_References_AndSortOrder_AreIndexed()
    {
        using var db = Routes();
        var route = db.Model.FindEntityType(typeof(Route))!;
        var indexes = route.GetIndexes().Select(i => string.Join(",", i.Properties.Select(p => p.Name))).ToList();

        Assert.Contains("RegionId", indexes);
        Assert.Contains("HubId", indexes);
        Assert.Contains("SortOrder,Id", indexes);
        Assert.Contains("BackupHubId,RegionId", indexes);
        Assert.DoesNotContain("BackupHubId", indexes);     // the declared composite index already starts with it
        Assert.DoesNotContain("DockId", indexes);            // Indexed = false
        Assert.DoesNotContain("StopIds", indexes);           // a list of ids is not indexed
        Assert.Empty(route.GetForeignKeys());                // and no foreign key constraint is added
    }

    // EnsureReferencesExistAsync

    [Fact]
    public async Task EnsureReferencesExist_PassesWhenEveryIdResolves_AndSkipsEmptyIds()
    {
        var ct = TestContext.Current.CancellationToken;
        var hub = Hub.Named("Main");
        var dock = Dock.Coded("D1");
        using var db = Routes();
        db.AddRange(hub, dock);
        await db.SaveChangesAsync(ct);

        await db.EnsureReferencesExistAsync(Route.Plan(North, hub.Id, new LocalizedText("a", "b"), dock: dock.Id, stops: [dock.Id, dock.Id]), ct);
        await db.EnsureReferencesExistAsync(Route.Plan(North, hub.Id, new LocalizedText("a", "b")), ct);
    }

    [Fact]
    public async Task EnsureReferencesExist_ThrowsForAMissingOrDeletedRow()
    {
        var ct = TestContext.Current.CancellationToken;
        var hub = Hub.Named("Old");
        var dock = Dock.Coded("D1");
        using var db = Routes();
        db.AddRange(hub, dock);
        await db.SaveChangesAsync(ct);
        db.Hubs.Remove(hub);
        await db.SaveChangesAsync(ct);

        var deleted = await Assert.ThrowsAsync<DomainException>(() =>
            db.EnsureReferencesExistAsync(Route.Plan(North, hub.Id, new LocalizedText("a", "b")), ct));
        Assert.Equal("unknown_hub", deleted.Code);
        Assert.Equal("The chosen hub does not exist.", deleted.Message);

        var live = Hub.Named("New");
        db.Hubs.Add(live);
        await db.SaveChangesAsync(ct);
        var stop = await Assert.ThrowsAsync<DomainException>(() =>
            db.EnsureReferencesExistAsync(Route.Plan(North, live.Id, new LocalizedText("a", "b"), stops: [dock.Id, Guid.CreateVersion7()]), ct));
        Assert.Equal("unknown_dock", stop.Code);
    }

    [Fact]
    public async Task EnsureReferencesExist_ThrowsTheExceptionTheCallerOrContextChooses()
    {
        var ct = TestContext.Current.CancellationToken;
        var route = Route.Plan(North, Guid.CreateVersion7(), new LocalizedText("a", "b"));

        using (var db = Routes())
        {
            var thrown = await Assert.ThrowsAsync<AppError>(() => db.EnsureReferencesExistAsync(
                route, missing => new AppError(missing.Message, missing.Code + "_custom"), ct));
            Assert.Equal("unknown_hub_custom", thrown.Code);
            Assert.Equal("The chosen hub does not exist.", thrown.Message);
        }

        using var app = new AppErrorRouteContext(new DbContextOptionsBuilder<AppErrorRouteContext>().UseSqlite(_connection).Options);
        var fromContext = await Assert.ThrowsAsync<AppError>(() => app.EnsureReferencesExistAsync(route, ct));
        Assert.Equal("hub_not_found", fromContext.Code);
        Assert.Equal("No such Hub.", fromContext.Message);
    }

    // LookupAsync

    [Fact]
    public async Task Lookup_MapsIdsToValues_IncludingSoftDeletedRows()
    {
        var ct = TestContext.Current.CancellationToken;
        var kept = Hub.Named("Kept");
        var gone = Hub.Named("Gone");
        using var db = Routes();
        db.Hubs.AddRange(kept, gone);
        await db.SaveChangesAsync(ct);
        db.Hubs.Remove(gone);
        await db.SaveChangesAsync(ct);

        var names = await db.Hubs.LookupAsync([kept.Id, gone.Id, kept.Id, Guid.CreateVersion7()], d => d.Name, cancellationToken: ct);
        Assert.Equal(2, names.Count);
        Assert.Equal("Gone", names[gone.Id]);

        var visible = await db.Hubs.LookupAsync([kept.Id, gone.Id], d => d.Name, includeDeleted: false, cancellationToken: ct);
        Assert.Equal(["Kept"], visible.Values);

        Assert.Empty(await db.Hubs.LookupAsync(Array.Empty<Guid>(), d => d.Name, cancellationToken: ct));
    }

    // Encapsulated collections

    [Fact]
    public void Encapsulated_MapsRecordsAsJson_PrimitivesAsPrimitiveCollections_AndEntitiesAsNavigations()
    {
        using var db = Routes();
        var tariff = db.Model.FindEntityType(typeof(Tariff))!;

        var bands = tariff.FindProperty(nameof(Tariff.Bands))!;
        Assert.Equal(typeof(string), bands.GetValueConverter()!.ProviderClrType);
        Assert.Equal("_bands", bands.FieldInfo!.Name);
        Assert.Equal("Bands", bands.GetColumnName());
        Assert.True(tariff.FindProperty(nameof(Tariff.ZoneIds))!.IsPrimitiveCollection);
        Assert.Equal("_notes", tariff.FindNavigation(nameof(Tariff.Notes))!.FieldInfo!.Name);
    }

    [Fact]
    public void Encapsulated_RoundTrips_AndSavesChangesMadeInPlace()
    {
        var zone = Guid.CreateVersion7();
        var tariff = Tariff.Create();
        tariff.AddBand(1, 4, 10m);
        tariff.AddBand(5, 8, 9m);
        tariff.Cover(zone);
        tariff.Tag("peak");
        tariff.Note("Weekends only");
        using (var db = Routes())
        {
            db.Tariffs.Add(tariff);
            db.SaveChanges();
        }

        using (var edit = Routes())
        {
            var loaded = edit.Tariffs.Include(t => t.Notes).Single();
            Assert.Equal([new Band(1, 4, 10m), new Band(5, 8, 9m)], loaded.Bands);
            Assert.Equal([zone], loaded.ZoneIds);
            Assert.Contains("peak", loaded.Tags);
            Assert.Equal("Weekends only", Assert.Single(loaded.Notes).Text);

            loaded.RemoveFirstBand();
            loaded.Cover(Guid.CreateVersion7());
            edit.SaveChanges();
        }

        using var read = Routes();
        var again = read.Tariffs.Single();
        Assert.Equal([new Band(5, 8, 9m)], again.Bands);
        Assert.Equal(2, again.ZoneIds.Count);
        Assert.Single(read.Tariffs.Where(t => t.ZoneIds.Contains(zone)));
    }

    // Table naming

    [Theory]
    [InlineData("Pricing", "pricings")]
    [InlineData("PricingChange", "pricing_changes")]
    [InlineData("Category", "categories")]
    [InlineData("TaxBox", "tax_boxes")]
    [InlineData("Day", "days")]
    [InlineData("Address", "addresses")]
    [InlineData("HTTPRequest", "http_requests")]
    [InlineData("Person", "people")]
    [InlineData("SalesPerson", "sales_people")]
    [InlineData("Child", "children")]
    [InlineData("Status", "statuses")]
    [InlineData("Analysis", "analyses")]
    public void TableName_IsSnakeCasePlural(string type, string table) =>
        Assert.Equal(table, TableNamingConvention.TableName(type, new TableNamingAttribute()));

    [Fact]
    public void TableName_CanKeepCaseAndSingular() =>
        Assert.Equal("PricingChange", TableNamingConvention.TableName("PricingChange", new TableNamingAttribute { SnakeCase = false, Plural = false }));

    [Fact]
    public void Tables_AreNamedAndPutInTheirSchema_UnlessConfigured()
    {
        using var db = new NamingContext(new DbContextOptionsBuilder<NamingContext>().UseSqlite(_connection).Options);

        var category = db.Model.FindEntityType(typeof(InvoiceLineCategory))!;
        Assert.Equal("invoice_line_categories", category.GetTableName());
        Assert.Equal("billing", category.GetSchema());
        Assert.Equal("tax_boxes", db.Model.FindEntityType(typeof(TaxBox))!.GetTableName());
        Assert.Equal("charges", db.Model.FindEntityType(typeof(Fee))!.GetTableName());
    }

    [Fact]
    public void Tables_KeepTheirNames_WithoutTableNaming()
    {
        using var db = Routes();
        Assert.Equal("Routes", db.Model.FindEntityType(typeof(Route))!.GetTableName());
    }

    // AssertVersion with a request

    [Fact]
    public void AssertVersion_ReadsTheVersionARequestCarries()
    {
        using var db = Routes();
        var tariff = Tariff.Create();
        db.Tariffs.Add(tariff);
        db.SaveChanges();

        db.AssertVersion(tariff, new EditTariff(null).ExpectedVersion);
        db.AssertVersion(tariff, new EditTariff(tariff.Version).ExpectedVersion);
        Assert.Throws<DbUpdateConcurrencyException>(() => db.AssertVersion(tariff, new EditTariff(tariff.Version + 1).ExpectedVersion));
    }
}
