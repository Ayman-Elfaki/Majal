[assembly: Majal.TranslatableOptions("en", "ar")]

namespace Majal.FunctionalTests;

public class LocalizedTextFunctionalTests
{
    [Fact]
    public void LocalizedText_HasAPropertyPerSupportedLocale_AndTrimsThem()
    {
        var text = new LocalizedText(" Hello ", "مرحبا");

        Assert.Equal("Hello", text.En);
        Assert.Equal("مرحبا", text.Ar);
        Assert.Equal("Hello", text.ToString());
    }

    [Theory]
    [InlineData("ar", "مرحبا")]
    [InlineData("ar-SA", "مرحبا")]
    [InlineData("en-US", "Hello")]
    [InlineData("fr", "Hello")]
    [InlineData(null, "Hello")]
    public void LocalizedText_In_MatchesTheLanguage_AndFallsBackToTheFirstLocale(string? locale, string expected)
    {
        var text = new LocalizedText("Hello", "مرحبا");

        Assert.Equal(expected, text.In(locale));
    }

    [Fact]
    public void LocalizedText_RequiresEveryLocale()
    {
        var error = Assert.Throws<DomainException>(() => new LocalizedText("Hello", " "));
        Assert.Equal("required", error.Code);
    }

    [Fact]
    public void LocalizedText_IsAValue()
    {
        Assert.Equal(new LocalizedText("Hello", "مرحبا"), new LocalizedText("Hello ", "مرحبا"));
    }

    [Fact]
    public void OptionalLocalizedText_FallsBackToAnotherLocale()
    {
        var text = new OptionalLocalizedText(null, "مرحبا");

        Assert.Equal("مرحبا", text.In("en"));
        Assert.Null(text.En);
        Assert.True(OptionalLocalizedText.Empty.IsEmpty);
        Assert.Null(OptionalLocalizedText.Empty.In("ar"));
    }
}
