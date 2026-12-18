using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Majal.EntityFrameworkCore.Tests;

public class TranslatableConventionTests
{
    [Fact]
    public void Query_OnlyReturnsEntitiesMatchingCurrentLocale()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;

        using (var seedContext = new TestDbContext(options, "en-US"))
        {
            seedContext.Database.EnsureCreated();
            seedContext.Articles.Add(new Article { Title = "Hello", Locale = "en-US" });
            seedContext.Articles.Add(new Article { Title = "Bonjour", Locale = "fr-FR" });
            seedContext.SaveChanges();
        }

        using var enContext = new TestDbContext(options, "en-US");
        var enArticles = enContext.Articles.ToList();
        Assert.Single(enArticles);
        Assert.Equal("Hello", enArticles[0].Title);

        using var frContext = new TestDbContext(options, "fr-FR");
        var frArticles = frContext.Articles.ToList();
        Assert.Single(frArticles);
        Assert.Equal("Bonjour", frArticles[0].Title);

        using var ignoreContext = new TestDbContext(options, "en-US");
        Assert.Equal(2, ignoreContext.Articles.IgnoreQueryFilters(MajalQueryFilters.TranslationOnly).Count());
    }

    [Fact]
    public void UseMajal_AddsTheLocaleFilter_ToAPlainTranslatableContext()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<PlainTranslatableContext>().UseSqlite(connection).Options;

        using (var seed = new PlainTranslatableContext(options, "en-US"))
        {
            seed.Database.EnsureCreated();
            seed.Articles.Add(new Article { Title = "Hello", Locale = "en-US" });
            seed.Articles.Add(new Article { Title = "Bonjour", Locale = "fr-FR" });
            seed.SaveChanges();
        }

        using var fr = new PlainTranslatableContext(options, "fr-FR");
        Assert.Equal("Bonjour", Assert.Single(fr.Articles.ToList()).Title);
        Assert.Equal(2, fr.Articles.IgnoreQueryFilters(MajalQueryFilters.TranslationOnly).Count());
    }

    private sealed class PlainTranslatableContext(DbContextOptions<PlainTranslatableContext> options, string locale)
        : DbContext(options), ITranslatableDbContext<string>
    {
        public string Locale { get; } = locale;

        public DbSet<Article> Articles => Set<Article>();

        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
            configurationBuilder.UseMajal(this).UseMajalTranslatables(this);
    }
}
