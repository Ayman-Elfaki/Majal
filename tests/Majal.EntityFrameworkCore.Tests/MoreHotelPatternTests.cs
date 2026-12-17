using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Majal.EntityFrameworkCore.Tests;

public enum ParcelSize
{
    Small,
    ExtraLarge,
}

[StoredAsNumber]
public enum ParcelPriority
{
    Low,
    High,
}

[Flags]
public enum ParcelHandling
{
    None = 0,
    Fragile = 1,
    KeepUpright = 2,
}

public enum ParcelColor
{
    Red,
    Green,
}

[Entity]
public sealed partial class Parcel
{
    public ParcelSize Size { get; private set; }

    public ParcelSize? PreviousSize { get; private set; }

    public ParcelPriority Priority { get; private set; }

    public ParcelHandling Handling { get; private set; }

    [StoredAsNumber]
    public ParcelColor Color { get; private set; }

    public ParcelColor Wrapping { get; private set; }

    public static Parcel Create(ParcelSize size) => new() { Size = size, Handling = ParcelHandling.Fragile | ParcelHandling.KeepUpright };
}

public sealed class ParcelContext(DbContextOptions<ParcelContext> options) : MajalDbContext(options)
{
    public DbSet<Parcel> Parcels => Set<Parcel>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Parcel>().Property(p => p.Wrapping).HasConversion<int>();
}

public sealed class MoreHotelPatternTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public MoreHotelPatternTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    private ParcelContext Parcels()
    {
        var db = new ParcelContext(new DbContextOptionsBuilder<ParcelContext>().UseSqlite(_connection).Options);
        db.Database.EnsureCreated();
        return db;
    }

    // Enums stored as names

    [Fact]
    public void Enums_AreStoredAsNames_AsWideAsTheLongestName()
    {
        using var db = Parcels();
        var size = db.Model.FindEntityType(typeof(Parcel))!.FindProperty(nameof(Parcel.Size))!;

        Assert.Equal(typeof(string), size.GetTypeMapping().Converter?.ProviderClrType);
        Assert.Equal("ExtraLarge".Length, size.GetMaxLength());
    }

    [Fact]
    public void Enums_RoundTripAsNames_IncludingNullable()
    {
        using (var db = Parcels())
        {
            db.Parcels.Add(Parcel.Create(ParcelSize.ExtraLarge));
            db.SaveChanges();
        }

        using var read = Parcels();
        var stored = read.Database.SqlQueryRaw<string>("SELECT \"Size\" AS \"Value\" FROM \"Parcels\"").Single();
        Assert.Equal("ExtraLarge", stored);
        var parcel = read.Parcels.Single();
        Assert.Equal(ParcelSize.ExtraLarge, parcel.Size);
        Assert.Null(parcel.PreviousSize);
        Assert.Equal(ParcelHandling.Fragile | ParcelHandling.KeepUpright, parcel.Handling);
    }

    [Theory]
    [InlineData(nameof(Parcel.Priority))] // [StoredAsNumber] on the enum
    [InlineData(nameof(Parcel.Color))] // [StoredAsNumber] on the property
    [InlineData(nameof(Parcel.Handling))] // [Flags]
    [InlineData(nameof(Parcel.Wrapping))] // explicit HasConversion<int>()
    public void Enums_StayNumbers_WhenOptedOut(string name)
    {
        using var db = Parcels();
        var property = db.Model.FindEntityType(typeof(Parcel))!.FindProperty(name)!;

        Assert.NotEqual(typeof(string), property.GetTypeMapping().Converter?.ProviderClrType);
        Assert.Null(property.GetMaxLength());
    }
}
