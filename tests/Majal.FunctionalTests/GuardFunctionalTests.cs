namespace Majal.FunctionalTests;

[Flags]
public enum Permission
{
    None = 0,
    Read = 1,
    Write = 2,
}

public class GuardFunctionalTests
{
    [Fact]
    public void Against_ThrowsADomainException_WithTheCode()
    {
        var error = Assert.Throws<DomainException>(() => Guard.Against(true, "Closed on Fridays.", "closed"));

        Assert.Equal("Closed on Fridays.", error.Message);
        Assert.Equal("closed", error.Code);
        Guard.Against(false, "never thrown");
    }

    [Fact]
    public void NotBlank_TrimsOrThrows()
    {
        Assert.Equal("Alice", Guard.NotBlank("  Alice ", "Name"));
        Assert.Equal("required", Assert.Throws<DomainException>(() => Guard.NotBlank(" ", "Name")).Code);
    }

    [Fact]
    public void MaxLength_RejectsLongerText()
    {
        Assert.Equal("too_long", Assert.Throws<DomainException>(() => Guard.MaxLength("abcd", 3, "Code")).Code);
        Assert.Equal("abc", Guard.MaxLength(" abc ", 3, "Code"));
    }

    [Theory]
    [InlineData("Ada@Example.com", "ada@example.com")]
    public void Email_NormalizesAValidAddress(string input, string expected) =>
        Assert.Equal(expected, Guard.Email(input));

    [Theory]
    [InlineData("not an email")]
    [InlineData("Ada <ada@example.com>")]
    public void Email_RejectsAnythingButAPlainAddress(string input) =>
        Assert.Equal("invalid_email", Assert.Throws<DomainException>(() => Guard.Email(input)).Code);

    [Theory]
    [InlineData("garden-suite", true)]
    [InlineData("Garden-Suite", true)]
    [InlineData("-garden", false)]
    [InlineData("garden--suite", false)]
    [InlineData("garden suite", false)]
    public void Slug_AllowsLettersDigitsAndSingleHyphens(string input, bool valid)
    {
        if (valid) Assert.Equal(input.ToLowerInvariant(), Guard.Slug(input));
        else Assert.Throws<DomainException>(() => Guard.Slug(input));
    }

    [Fact]
    public void Defined_RejectsAnUndeclaredEnumValue()
    {
        Assert.Equal(DayOfWeek.Friday, Guard.Defined(DayOfWeek.Friday, "Day"));
        Assert.Throws<DomainException>(() => Guard.Defined((DayOfWeek)42, "Day"));
    }

    [Fact]
    public void Numbers_AndIds_AreChecked()
    {
        Assert.Throws<DomainException>(() => Guard.Positive(0m, "Price"));
        Assert.Throws<DomainException>(() => Guard.NotNegative(-1, "Stock"));
        Assert.Throws<DomainException>(() => Guard.NotEmpty(Guid.Empty, "Customer"));
        Assert.Null(Guard.Url(" ", "Website"));
        Assert.Throws<DomainException>(() => Guard.Url("ftp://example.com", "Website"));
    }

    [Fact]
    public void Exceptions_CarryWhatAHostNeedsToMapThem()
    {
        var missing = NotFoundException.For<Document>(42);
        var conflict = new ConflictException("The slot was just taken.");

        Assert.Equal("Document '42' was not found.", missing.Message);
        Assert.Equal(nameof(Document), missing.Resource);
        Assert.Equal("conflict", conflict.Code);
        Assert.IsAssignableFrom<DomainException>(conflict);
    }

    [Fact]
    public void Defined_AcceptsCombinationsOfFlags_ButNotUnknownBits()
    {
        Assert.Equal(Permission.Read | Permission.Write, Guard.Defined(Permission.Read | Permission.Write, "Permission"));
        Assert.Throws<DomainException>(() => Guard.Defined((Permission)4, "Permission"));
    }

    [Fact]
    public void Url_KeepsPercentEncoding()
    {
        Assert.Equal("https://x.com/a%20b?q=1&r=%26", Guard.Url("https://x.com/a%20b?q=1&r=%26"));
    }

    [Theory]
    [InlineData("a@b")]
    [InlineData("a@b.")]
    [InlineData("a@.com")]
    public void Email_RequiresADottedDomain(string email)
    {
        Assert.Equal("invalid_email", Assert.Throws<DomainException>(() => Guard.Email(email)).Code);
    }

    [Fact]
    public void MaxLength_UsesItsCodeForTheLength_AndRequiredForBlank()
    {
        Assert.Equal("required", Assert.Throws<DomainException>(() => Guard.MaxLength(" ", 5, "Name", "name_too_long")).Code);
        Assert.Equal("name_too_long", Assert.Throws<DomainException>(() => Guard.MaxLength("toolong", 5, "Name", "name_too_long")).Code);
    }
}
