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
    public void OptionalText_FallsBackToAnotherLocale_AndStoresBlanksAsNull()
    {
        var text = new Localized<string?>("  ", " مرحبا ");

        Assert.Equal("مرحبا", text.In("en"));
        Assert.Null(text.En);
        Assert.Equal("مرحبا", text.Ar);
        Assert.True(Localized<string?>.Empty.IsEmpty);
        Assert.Null(Localized<string?>.Empty.In("ar"));
    }

    [Fact]
    public void Localized_FallsBackToAPresentLocale_AndListsDistinctValues()
    {
        var logo = Guid.CreateVersion7();
        var asset = new Localized<Guid?>(logo, null);

        Assert.Equal(logo, asset.In("ar"));
        Assert.Equal(logo, asset.In("en-GB"));
        Assert.Equal([logo], asset.Values().Select(v => v!.Value));
        Assert.False(asset.IsEmpty);
        Assert.True(Localized<Guid?>.Empty.IsEmpty);
        Assert.Null(Localized<Guid?>.Empty.In("en"));
    }

    [Fact]
    public void Localized_PrefersTheRequestedLocale()
    {
        var banner = new Localized<string?>("banner-en.png", "banner-ar.png");

        Assert.Equal("banner-ar.png", banner.In("ar"));
        Assert.Equal("banner-en.png", banner.In("fr"));
        Assert.Equal(new Localized<string?>("banner-en.png", "banner-ar.png"), banner);
    }

    [Fact]
    public void Localized_TreatsNullAndBlankAsMissing_ButNotZero()
    {
        Assert.Equal("مرحبا", new Localized<string?>(" ", "مرحبا").In("en"));
        Assert.Equal(0, new Localized<int>(0, 5).In("en"));
        Assert.False(new Localized<int>(0, 0).IsEmpty);
    }

    [Fact]
    public void ThrowIfMissingTranslations_ThrowsDomainExceptionWithMissingTranslationsCode()
    {
        ITranslatable<string>[] items = [new TranslationItem("en")];
        var error = Assert.Throws<DomainException>(() => items.ThrowIfMissingTranslations());
        Assert.Equal("missing_translations", error.Code);
    }

    private sealed class TranslationItem(string locale) : ITranslatable<string>
    {
        public string Locale { get; } = locale;
    }
}
