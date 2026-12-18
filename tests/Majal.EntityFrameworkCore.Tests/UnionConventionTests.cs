#if NET11_0_OR_GREATER
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Majal.EntityFrameworkCore.Tests;

// Two cases with the same JSON shape: only the stored tag tells them apart.
public sealed record GiftTender(string Code);

public sealed record VoucherTender(string Code);

public sealed record CardTender(string Holder, string Last4);

public union Tender(CardTender, GiftTender, VoucherTender);

// Primitive cases: a percentage off, or a promotion code.
public union Adjustment(decimal, string);

[Aggregate]
public sealed partial class Till
{
    public string Name { get; private set; } = string.Empty;

    public Tender Tender { get; private set; }

    public Adjustment? Adjustment { get; private set; }

    public static Till Open(string name, Tender tender, Adjustment? adjustment = null) =>
        new() { Name = name, Tender = tender, Adjustment = adjustment };

    public void Pay(Tender tender) => Tender = tender;

    public void Adjust(Adjustment? adjustment) => Adjustment = adjustment;
}

public sealed class TillContext(DbContextOptions<TillContext> options) : MajalDbContext(options)
{
    public DbSet<Till> Tills => Set<Till>();
}

public sealed class UntaggedTillContext(DbContextOptions<UntaggedTillContext> options) : MajalDbContext(options)
{
    public DbSet<Till> Tills => Set<Till>();

    protected override void ConfigureMajal(MajalConventionOptions options) =>
        options.Conventions &= ~MajalConventions.Unions;
}

public sealed class UnionConventionTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public UnionConventionTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    private TillContext Context(bool create = false)
    {
        var db = new TillContext(new DbContextOptionsBuilder<TillContext>().UseSqlite(_connection).Options);
        if (create) db.Database.EnsureCreated();
        return db;
    }

    private string Column(string column) => Context().Database.SqlQueryRaw<string>(column switch
    {
        nameof(Till.Tender) => "SELECT Tender AS Value FROM tills",
        _ => "SELECT Adjustment AS Value FROM tills",
    }).Single();

    [Fact]
    public void UnionProperty_IsAJsonColumn()
    {
        using var db = Context(create: true);
        var till = db.Model.FindEntityType(typeof(Till))!;

        Assert.Equal(typeof(string), till.FindProperty(nameof(Till.Tender))!.GetValueConverter()!.ProviderClrType);
        Assert.Equal(typeof(string), till.FindProperty(nameof(Till.Adjustment))!.GetValueConverter()!.ProviderClrType);
        Assert.True(till.FindProperty(nameof(Till.Adjustment))!.IsNullable);
    }

    [Fact]
    public void Union_IsStoredTaggedWithItsCase_AndReadBack()
    {
        using (var db = Context(create: true))
        {
            db.Tills.Add(Till.Open("Front", new CardTender("Ann", "4242"), 12.5m));
            db.SaveChanges();
        }

        Assert.Equal("""{"$case":"CardTender","value":{"holder":"Ann","last4":"4242"}}""", Column("Tender"));
        Assert.Equal("""{"$case":"Decimal","value":12.5}""", Column("Adjustment"));

        using var read = Context();
        var loaded = read.Tills.Single();
        Assert.True(loaded.Tender is CardTender { Holder: "Ann", Last4: "4242" });
        Assert.True(loaded.Adjustment is 12.5m);
    }

    [Fact]
    public void CasesOfTheSameShape_AreToldApartByTheirTag()
    {
        using (var db = Context(create: true))
        {
            db.Tills.Add(Till.Open("Gift", new GiftTender("G-1")));
            db.Tills.Add(Till.Open("Voucher", new VoucherTender("V-1")));
            db.SaveChanges();
        }

        using var read = Context();
        Assert.IsType<GiftTender>(read.Tills.Single(t => t.Name == "Gift").Tender.Value);
        Assert.IsType<VoucherTender>(read.Tills.Single(t => t.Name == "Voucher").Tender.Value);
    }

    [Fact]
    public void ChangingTheCase_IsSaved_AndANullUnionIsANullColumn()
    {
        using (var db = Context(create: true))
        {
            db.Tills.Add(Till.Open("Front", new CardTender("Ann", "4242"), "SPRING"));
            db.SaveChanges();
        }

        using (var db = Context())
        {
            var till = db.Tills.Single();
            till.Pay(new GiftTender("G-9"));
            till.Adjust(null);
            db.SaveChanges();
        }

        Assert.Null(Context().Database.SqlQueryRaw<string?>("SELECT Adjustment AS Value FROM tills").Single());

        using var read = Context();
        var loaded = read.Tills.Single();
        var label = loaded.Tender switch
        {
            CardTender card => card.Last4,
            GiftTender gift => gift.Code,
            VoucherTender voucher => voucher.Code,
            null => "none",
        };
        Assert.Equal("G-9", label);
        Assert.Null(loaded.Adjustment);
    }

    [Fact]
    public void AnEmptyUnion_IsStoredAsJsonNull()
    {
        using (var db = Context(create: true))
        {
            db.Tills.Add(Till.Open("Empty", default));
            db.SaveChanges();
        }

        Assert.Equal("null", Column("Tender"));
        using var read = Context();
        Assert.Null(read.Tills.Single().Tender.Value);
    }

    [Fact]
    public void TurningTheConventionOff_LeavesTheUnionUnmapped()
    {
        using var db = new UntaggedTillContext(new DbContextOptionsBuilder<UntaggedTillContext>().UseSqlite(_connection).Options);
        Assert.ThrowsAny<InvalidOperationException>(() => db.Model);
    }

    [Fact]
    public void ConverterFactory_WritesTheTaggedForm_ForApis()
    {
        var options = MajalUnions.WithTaggedUnions(null);

        var json = JsonSerializer.Serialize<Tender>(new VoucherTender("V-2"), options);
        Assert.Equal("""{"$case":"VoucherTender","value":{"code":"V-2"}}""", json);
        Assert.True(JsonSerializer.Deserialize<Tender>(json, options) is VoucherTender { Code: "V-2" });

        var unknown = Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<Tender>("""{"$case":"Cash","value":{}}""", options));
        Assert.Contains("CardTender, GiftTender, VoucherTender", unknown.Message);
    }

    [Fact]
    public void CasesOf_ListsTheStoredNames()
    {
        var cases = MajalUnions.CasesOf(typeof(Adjustment));
        Assert.Equal(typeof(decimal), cases["Decimal"]);
        Assert.Equal(typeof(string), cases["String"]);
    }

    [Fact]
    public async Task TryGetAsync_ReturnsTheEntity_OrTheMissAsAValue()
    {
        Guid id;
        using (var db = Context(create: true))
        {
            var till = Till.Open("Front", new GiftTender("G-1"));
            db.Tills.Add(till);
            db.SaveChanges();
            id = till.Id;
        }

        using var read = Context();
        var found = await read.Tills.TryGetAsync(id, TestContext.Current.CancellationToken);
        Assert.True(found is Till { Name: "Front" });
        Assert.True(found.Succeeded);

        var missing = Guid.CreateVersion7();
        var outcome = await read.Tills.TryGetAsync(missing, TestContext.Current.CancellationToken);
        var label = outcome switch
        {
            Till till => till.Name,
            NotFoundError error => $"{error.Resource}:{error.Key}",
            DomainError error => error.Code,
            null => "none",
        };
        Assert.Equal($"Till:{missing}", label);
        Assert.Equal($"Till '{missing}' was not found.", Assert.Throws<NotFoundException>(() => outcome.GetValueOrThrow()).Message);
    }

    [Fact]
    public void OutcomeTry_TurnsMajalsExceptionsIntoValues_AndBack()
    {
        var rule = Outcome.Try<int>(() => throw new ConflictException("Taken.", "slot_taken") { Details = 3 });
        Assert.True(rule is DomainError { Code: "slot_taken", Kind: DomainErrorKind.Conflict, Details: 3 });
        Assert.Equal("slot_taken", Assert.Throws<ConflictException>(() => rule.GetValueOrThrow()).Code);

        var guard = Outcome.Try(() => Guard.Positive(-1m, "Amount"));
        Assert.True(guard is DomainError { Code: "not_positive", Kind: DomainErrorKind.Rule });

        Assert.True(Outcome.Try(() => 42) is 42);
        Assert.Throws<InvalidOperationException>(() => Outcome.Try<int>(() => throw new InvalidOperationException()));
        Assert.Throws<InvalidOperationException>(() => default(Outcome<int>).GetValueOrThrow());
    }
}
#endif
