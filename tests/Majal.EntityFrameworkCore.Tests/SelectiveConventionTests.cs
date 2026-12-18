using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Majal.EntityFrameworkCore.Tests;

// An application's own contracts, as Hotel has its own IBranchScoped and ISortable.
public interface IRegionScoped
{
    Guid RegionId { get; }
}

public interface IOrdered
{
    int Position { get; }
}

[AttributeUsage(AttributeTargets.Property)]
public sealed class TenantKeyAttribute : Attribute;

public enum Shade
{
    Light,
    Dark,
}

public sealed record Swatch(string Name, Shade Shade);

[Aggregate, SoftDeletable]
public sealed partial class Palette : IRegionScoped, IOrdered
{
    public string Name { get; private set; } = string.Empty;

    public Shade Shade { get; private set; }

    public Guid RegionId { get; private set; }

    public int Position { get; private set; }

    [TenantKey] public Guid TenantId { get; private set; }

    public LocalizedText Title { get; private set; } = null!;

    [Encapsulated] public partial IReadOnlyList<Swatch> Swatches { get; }

    [Encapsulated] public partial IReadOnlyList<Guid> OwnerIds { get; }

    public static Palette Create(string name, Shade shade, Swatch swatch, Guid owner)
    {
        var palette = new Palette { Name = name, Shade = shade, Title = new LocalizedText(name, name) };
        palette._swatches.Add(swatch);
        palette._ownerIds.Add(owner);
        return palette;
    }
}

[Entity]
public sealed partial class Sms
{
    public string To { get; private set; } = string.Empty;
}

[Entity, System.ComponentModel.DataAnnotations.Schema.Table("outbox"), DatabaseSchema("messaging")]
public sealed partial class OutgoingMessage
{
    public string Body { get; private set; } = string.Empty;
}

/// <summary>A plain context, as Hotel's: some of Majal's conventions, set up for PostgreSQL-style JSON columns.</summary>
public sealed class PlainPaletteContext(DbContextOptions<PlainPaletteContext> options) : DbContext(options)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public DbSet<Palette> Palettes => Set<Palette>();

    public DbSet<Sms> Messages => Set<Sms>();

    public DbSet<OutgoingMessage> Outbox => Set<OutgoingMessage>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.UseMajal(configure: majal =>
        {
            majal.Conventions = MajalConventions.Model | MajalConventions.LocalizedValues | MajalConventions.TableNaming |
                                MajalConventions.InferredIndexes | MajalConventions.EncapsulatedCollections;
            majal.Collections.ColumnType = "jsonb";
            majal.Collections.PrimitivesAsJson = true;
            majal.Collections.JsonOptions = Json;
            majal.Indexes.Index<IRegionScoped>(nameof(IRegionScoped.RegionId))
                .Index<IOrdered>(nameof(IOrdered.Position), "Id")
                .IndexMarked<TenantKeyAttribute>();
            majal.Tables.Fallback = new TableNamingAttribute();
            majal.Tables.Pluralize = word => word == "Sms" ? word : null;
        });

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Palette>().HasIndex(p => p.Name).IsUnique();
}

/// <summary>A Majal context with some conventions turned off.</summary>
public sealed class TrimmedPaletteContext(DbContextOptions<TrimmedPaletteContext> options) : MajalDbContext(options)
{
    public DbSet<Palette> Palettes => Set<Palette>();

    protected override void ConfigureMajal(MajalConventionOptions options) =>
        options.Conventions &= ~(MajalConventions.EnumsAsNames | MajalConventions.VersionToken |
                                 MajalConventions.SoftDeleteFilter | MajalConventions.SoftDeleteUniqueIndexes);

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Palette>().HasIndex(p => p.Name).IsUnique();
}

/// <summary>The same Majal context with every convention.</summary>
public sealed class FullPaletteContext(DbContextOptions<FullPaletteContext> options) : MajalDbContext(options)
{
    public DbSet<Palette> Palettes => Set<Palette>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Palette>().HasIndex(p => p.Name).IsUnique();
}

public sealed class SelectiveConventionTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public SelectiveConventionTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    private TContext Create<TContext>(Func<DbContextOptions<TContext>, TContext> create)
        where TContext : DbContext
    {
        var db = create(new DbContextOptionsBuilder<TContext>().UseSqlite(_connection).Options);
        db.Database.EnsureCreated();
        return db;
    }

    private static List<string> Indexes(IEntityType entityType) =>
        entityType.GetIndexes().Select(i => string.Join(",", i.Properties.Select(p => p.Name))).ToList();

    [Fact]
    public void PlainContext_GetsOnlyTheConventionsItPicks()
    {
        using var db = Create<PlainPaletteContext>(o => new PlainPaletteContext(o));
        var palette = db.Model.FindEntityType(typeof(Palette))!;

        Assert.Equal(typeof(int), palette.FindProperty(nameof(Palette.Shade))!.GetTypeMapping().Converter!.ProviderClrType);        // enums stay numbers
        Assert.False(palette.FindProperty(nameof(Palette.Version))!.IsConcurrencyToken);      // no version token
        Assert.Empty(palette.GetDeclaredQueryFilters());                                      // no soft-delete filter
        Assert.Null(palette.GetIndexes().Single(i => i.IsUnique).GetFilter());               // unique index unfiltered
        Assert.Equal(ValueGenerated.Never, palette.FindProperty(nameof(Palette.Id))!.ValueGenerated);
        Assert.Equal("Title", palette.FindComplexProperty(nameof(Palette.Title))!.ComplexType.GetContainerColumnName());
    }

    [Fact]
    public void MajalContext_TurnsConventionsOff_AndKeepsTheRest()
    {
        using var trimmed = Create<TrimmedPaletteContext>(o => new TrimmedPaletteContext(o));
        var palette = trimmed.Model.FindEntityType(typeof(Palette))!;
        Assert.Equal(typeof(int), palette.FindProperty(nameof(Palette.Shade))!.GetTypeMapping().Converter!.ProviderClrType);
        Assert.False(palette.FindProperty(nameof(Palette.Version))!.IsConcurrencyToken);
        Assert.Empty(palette.GetDeclaredQueryFilters());
        Assert.Null(palette.GetIndexes().Single(i => i.IsUnique).GetFilter());
        Assert.Equal("Title", palette.FindComplexProperty(nameof(Palette.Title))!.ComplexType.GetContainerColumnName());

        using var full = Create<FullPaletteContext>(o => new FullPaletteContext(o));
        var all = full.Model.FindEntityType(typeof(Palette))!;
        Assert.Equal(typeof(string), all.FindProperty(nameof(Palette.Shade))!.GetTypeMapping().Converter!.ProviderClrType);
        Assert.True(all.FindProperty(nameof(Palette.Version))!.IsConcurrencyToken);
        Assert.Contains(all.GetDeclaredQueryFilters(), f => f.Key == MajalQueryFilters.SoftDelete);
        Assert.NotNull(all.GetIndexes().Single(i => i.IsUnique).GetFilter());
    }

    [Fact]
    public void Collections_AreJsonbColumns_WithTheGivenSerializerOptions_PrimitivesIncluded()
    {
        using var db = Create<PlainPaletteContext>(o => new PlainPaletteContext(o));
        var palette = db.Model.FindEntityType(typeof(Palette))!;

        var swatches = palette.FindProperty(nameof(Palette.Swatches))!;
        var owners = palette.FindProperty(nameof(Palette.OwnerIds))!;
        Assert.Equal("jsonb", swatches.GetColumnType());
        Assert.Equal("jsonb", owners.GetColumnType());
        Assert.False(owners.IsPrimitiveCollection);
        Assert.Equal(typeof(string), owners.GetValueConverter()!.ProviderClrType);

        var owner = Guid.CreateVersion7();
        db.Palettes.Add(Palette.Create("Sea", Shade.Dark, new Swatch("Deep", Shade.Dark), owner));
        db.SaveChanges();

        var json = db.Database.SqlQueryRaw<string>("SELECT Swatches AS Value FROM palettes").Single();
        Assert.Equal("""[{"name":"Deep","shade":"Dark"}]""", json);

        using var read = new PlainPaletteContext(new DbContextOptionsBuilder<PlainPaletteContext>().UseSqlite(_connection).Options);
        var loaded = read.Palettes.Single();
        Assert.Equal([new Swatch("Deep", Shade.Dark)], loaded.Swatches);
        Assert.Equal([owner], loaded.OwnerIds);
    }

    [Fact]
    public void AppContracts_AndMarkerAttributes_AreIndexed()
    {
        using var db = Create<PlainPaletteContext>(o => new PlainPaletteContext(o));
        var indexes = Indexes(db.Model.FindEntityType(typeof(Palette))!);

        Assert.Contains("RegionId", indexes);
        Assert.Contains("Position,Id", indexes);
        Assert.Contains("TenantId", indexes);
    }

    [Fact]
    public void IrregularPlurals_AndTableAttributes_NameTables()
    {
        using var db = Create<PlainPaletteContext>(o => new PlainPaletteContext(o));

        Assert.Equal("palettes", db.Model.FindEntityType(typeof(Palette))!.GetTableName());
        Assert.Equal("sms", db.Model.FindEntityType(typeof(Sms))!.GetTableName());

        var outgoing = db.Model.FindEntityType(typeof(OutgoingMessage))!;
        Assert.Equal("outbox", outgoing.GetTableName());
        Assert.Equal("messaging", outgoing.GetSchema());
    }

    [Fact]
    public void TableName_UsesThePluralizer_ForTheLastWordOnly()
    {
        var naming = new TableNamingAttribute();
        Assert.Equal("people", TableNamingConvention.TableName("Person", naming, w => w == "Person" ? "People" : null));
        Assert.Equal("sales_people", TableNamingConvention.TableName("SalesPerson", naming, w => w == "Person" ? "People" : null));
        Assert.Equal("invoice_lines", TableNamingConvention.TableName("InvoiceLine", naming, _ => null));
    }
}
