namespace Majal.FunctionalTests;

public class ValueObjectFunctionalTests
{
    [Fact]
    public void GenericValueObject_Equality_Works()
    {
        var id1 = ProjectId.Create(1);
        var id2 = ProjectId.Create(1);
        var id3 = ProjectId.Create(2);

        Assert.Equal(id1, id2);
        Assert.True(id1 == id2);
        Assert.False(id1 == id3);
        Assert.NotEqual(id1, id3);
    }

    [Fact]
    public void GenericValueObject_Comparison_Works()
    {
        var amount1 = Amount.Create(10.5m);
        var amount2 = Amount.Create(20.0m);

        Assert.True(amount1 < amount2);
        Assert.True(amount2 > amount1);
        Assert.Equal(-1, amount1.CompareTo(amount2));
    }

    [Fact]
    public void ComplexValueObject_Equality_Works()
    {
        var money1 = Money.Create(100, "USD");
        var money2 = Money.Create(100, "USD");
        var money3 = Money.Create(100, "EUR");
        var money4 = Money.Create(200, "USD");

        Assert.Equal(money1, money2);
        Assert.True(money1 == money2);
        Assert.NotEqual(money1, money3);
        Assert.NotEqual(money1, money4);
    }

    [Fact]
    public void ComplexValueObjectWithList_Equality_Works()
    {
        var coupon1 = Coupon.Create(100, [DayOfWeek.Monday, DayOfWeek.Tuesday]);
        var coupon2 = Coupon.Create(100, [DayOfWeek.Monday, DayOfWeek.Tuesday]);
        var coupon3 = Coupon.Create(100, [DayOfWeek.Monday, DayOfWeek.Wednesday]);
        var coupon4 = Coupon.Create(200, [DayOfWeek.Monday, DayOfWeek.Tuesday]);

        Assert.Equal(coupon1, coupon2);
        Assert.True(coupon1 == coupon2);
        Assert.NotEqual(coupon1, coupon3);
        Assert.NotEqual(coupon1, coupon4);
    }

    [Fact]
    public void ComplexValueObjectWithList_HashCode_Works()
    {
        var money1 = Money.Create(100, "USD");
        var money2 = Money.Create(100, "USD");

        Assert.Equal(money1.GetHashCode(), money2.GetHashCode());
    }

    [Fact]
    public void ComplexValueObjectWithList_ToString_Works()
    {
        var coupon = Coupon.Create(100, [DayOfWeek.Monday, DayOfWeek.Tuesday]);
        var toString = coupon.ToString();

        Assert.Contains("Days = [Monday, Tuesday]", toString);
        Assert.Contains("Discount = 100", toString);
    }

    [Fact]
    public void GenericValueObjectWithList_ToString_Works()
    {
        var tags = Tags.Create(["tag1", "tag2"]);
        var toString = tags.ToString();

        Assert.Equal("{ Values = [tag1, tag2] }", toString);
    }

    [Fact]
    public void EnumBasedValueObject_StaticFields_Work()
    {
        Assert.Equal(ProductStatus.Draft, Status.Draft.Value);
        Assert.Equal(ProductStatus.Active, Status.Active.Value);
        Assert.Equal(ProductStatus.Deleted, Status.Deleted.Value);
        Assert.Equal(Status.Active, Status.Create(ProductStatus.Active));
    }

    [Fact]
    public void EnumBasedValueObject_Equality_Works()
    {
        var active1 = Status.Active;
        var active2 = Status.Create(ProductStatus.Active);
        var draft = Status.Draft;

        Assert.Equal(active1, active2);
        Assert.True(active1 == active2);
        Assert.False(active1 == draft);
        Assert.True(active1 != draft);
        Assert.Equal(active1.GetHashCode(), active2.GetHashCode());
    }

    [Fact]
    public void ReferenceValueObject_NullEqualsNull_AndUnequalLengthComponents_ReturnExpectedResults()
    {
        RefMoney? left = null;
        RefMoney? right = null;
        Assert.True(left == right);
        Assert.False(left != right);

        var longer = Bag.Create(["a", "b"]);
        var shorter = Bag.Create(["a"]);
        Assert.False(longer.Equals(shorter));
        Assert.False(shorter.Equals(longer));
        Assert.IsAssignableFrom<IValueObject>(longer);
        Assert.IsAssignableFrom<IValueObject>(Status.Active);
    }

    [Fact]
    public void BoolAndCharValueObjects_AndCultureInvariantJson_Work()
    {
        Assert.True(FlagVo.TryParse("true", null, out var flag) && flag.Value);
        Assert.True(GradeVo.TryParse("A", null, out var grade) && grade.Value == 'A');

        var originalCulture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("fr-FR");
            var amount = Amount.Create(12.34m);
            var json = System.Text.Json.JsonSerializer.Serialize(amount);
            var roundTripped = System.Text.Json.JsonSerializer.Deserialize<Amount>(json);
            Assert.Equal(amount, roundTripped);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void EntityWithStringId_DoesNotThrowWhenTransient()
    {
        var a = StringKeyEntity.Empty();
        var b = StringKeyEntity.Empty();
        Assert.False(a.Equals(b));
        Assert.Equal(0, a.CompareTo(b));
    }

    [Fact]
    public void EnumBasedValueObject_Comparison_Works()
    {
        Assert.True(Status.Draft < Status.Active);
        Assert.True(Status.Active > Status.Draft);
        Assert.Equal(-1, Status.Draft.CompareTo(Status.Active));
        Assert.Equal(1, Status.Deleted.CompareTo(Status.Active));
        Assert.Equal(0, Status.Active.CompareTo(Status.Create(ProductStatus.Active)));
    }

    [Fact]
    public void EnumBasedValueObject_Parsing_Works()
    {
        Assert.Equal(Status.Active, Status.Parse("Active"));
        Assert.Equal(Status.Active, Status.Parse("active"));
        Assert.Equal(Status.Active, Status.Parse("ACTIVE"));

        Assert.True(Status.TryParse("Draft", null, out var parsedDraft));
        Assert.Equal(Status.Draft, parsedDraft);

        Assert.False(Status.TryParse("InvalidStatus", null, out _));
        Assert.False(Status.TryParse("999", null, out _));
        Assert.False(Status.TryParse(null, null, out _));
        Assert.False(Status.TryParse("   ", null, out _));
    }

    [Fact]
    public void EnumBasedValueObject_ToString_Works()
    {
        Assert.Equal("Active", Status.Active.ToString());
        Assert.Equal("Draft", Status.Draft.ToString());
    }

    [Fact]
    public void EnumBasedValueObject_JsonRoundtrip_Works()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(Status.Active);
        Assert.Equal("\"Active\"", json);

        var fromStringJson = System.Text.Json.JsonSerializer.Deserialize<Status>(json);
        Assert.Equal(Status.Active, fromStringJson);

        var fromNumberJson = System.Text.Json.JsonSerializer.Deserialize<Status>("1");
        Assert.Equal(Status.Active, fromNumberJson);
    }

    [Fact]
    public void NumericValueObject_SerializesAsJsonNumber_AndReadsNumberOrString()
    {
        var projectId = ProjectId.Create(42);
        Assert.Equal("42", System.Text.Json.JsonSerializer.Serialize(projectId));
        Assert.Equal(projectId, System.Text.Json.JsonSerializer.Deserialize<ProjectId>("42"));
        Assert.Equal(projectId, System.Text.Json.JsonSerializer.Deserialize<ProjectId>("\"42\""));

        var amount = Amount.Create(12.34m);
        Assert.Equal("12.34", System.Text.Json.JsonSerializer.Serialize(amount));
        Assert.Equal(amount, System.Text.Json.JsonSerializer.Deserialize<Amount>("12.34"));
        Assert.Equal(amount, System.Text.Json.JsonSerializer.Deserialize<Amount>("\"12.34\""));
    }

    [Fact]
    public void ValueObject_OrderingOperators_IncludeLessOrEqualAndGreaterOrEqual_AndHandleNulls()
    {
        var a1 = Amount.Create(10m);
        var a1Copy = Amount.Create(10m);
        var a2 = Amount.Create(20m);

        Assert.True(a1 <= a1Copy);
        Assert.True(a1 >= a1Copy);
        Assert.True(a1 <= a2);
        Assert.True(a2 >= a1);

        RefMoney? none = null;
        RefMoney? otherNone = null;
        var r1 = RefMoney.Create(5m);
        var r2 = RefMoney.Create(10m);

        Assert.True(none < r1);
        Assert.True(none <= r1);
        Assert.True(none <= otherNone);
        Assert.True(none >= otherNone);
        Assert.False(none < otherNone);
        Assert.False(none > otherNone);
        Assert.True(r1 > none);
        Assert.True(r2 >= r1);
    }

    [Fact]
    public void ReferenceValueObject_CompareTo_OrdersShorterComponentListBeforeLonger()
    {
        var shorter = Bag.Create(["a"]);
        var longer = Bag.Create(["a", "b"]);

        Assert.True(shorter.CompareTo(longer) < 0);
        Assert.True(longer.CompareTo(shorter) > 0);
        Assert.True(shorter < longer);
        Assert.True(longer > shorter);
    }

    [Fact]
    public void SingleValueObject_DefaultStringToString_ReturnsEmptyString()
    {
        StringVo empty = default;
        Assert.Equal(string.Empty, empty.ToString());
    }

    [Fact]
    public void SingleValueObject_TypeConverter_RoundTripsString()
    {
        var converter = System.ComponentModel.TypeDescriptor.GetConverter(typeof(Amount));
        var original = Amount.Create(15.5m);

        Assert.True(converter.CanConvertTo(typeof(string)));
        var text = converter.ConvertToString(null, System.Globalization.CultureInfo.InvariantCulture, original);
        Assert.Equal("15.5", text);

        var parsed = converter.ConvertFromString(null, System.Globalization.CultureInfo.InvariantCulture, text!);
        Assert.Equal(original, parsed);
    }
}

[ValueObject]
public readonly partial struct Tags
{
    public List<string> Values { get; init; }

    public static Tags Create(List<string> values) => new() { Values = values };

    private IEnumerable<object> GetEqualityComponents()
    {
        yield return Values;
    }
}

[ValueObject<int>]
public readonly partial struct ProjectId;

[ValueObject<decimal>]
public readonly partial struct Amount;

[ValueObject]
public readonly partial struct Money
{
    public decimal Amount { get; init; }
    public string Currency { get; init; }

    public static Money Create(decimal amount, string currency) => new() { Amount = amount, Currency = currency };

    private IEnumerable<object> GetEqualityComponents()
    {
        yield return Amount;
        yield return Currency;
    }
}

[ValueObject]
public readonly partial struct Coupon
{
    public decimal Discount { get; init; }
    public List<DayOfWeek> Days { get; init; }

    public static Coupon Create(decimal discount, IEnumerable<DayOfWeek> days)
    {
        return new Coupon
        {
            Days = [..days],
            Discount = discount
        };
    }

    private IEnumerable<object> GetEqualityComponents()
    {
        yield return Days;
        yield return Discount;
    }
}

public enum ProductStatus
{
    Draft = 0,
    Active = 1,
    Deleted = 2
}

[ValueObject<ProductStatus>]
public readonly partial struct Status;

[ValueObject]
public sealed partial class RefMoney
{
    public decimal Amount { get; init; }
    public static RefMoney Zero => new() { Amount = 0m };
    public int this[int index] => index;
    public static RefMoney Create(decimal amount) => new() { Amount = amount };
    private IEnumerable<object?> GetEqualityComponents() { yield return Amount; }
}

[ValueObject]
public sealed partial class Bag
{
    public List<string> Items { get; init; } = [];
    public static Bag Create(List<string> items) => new() { Items = items };
    private IEnumerable<object?> GetEqualityComponents()
    {
        foreach (var item in Items) yield return item;
    }
}

[ValueObject<bool>]
public readonly partial struct FlagVo;

[ValueObject<char>]
public readonly partial struct GradeVo;

[ValueObject<string>]
public readonly partial struct StringVo;

[Entity<string>]
public sealed partial class StringKeyEntity
{
    public static StringKeyEntity Empty() => new();
}