namespace Majal.FunctionalTests;

public class SoftDeletableFunctionalTests
{
    [Fact]
    public void SoftDeletable_ImplementsInterface_AndDefaultsToNotDeleted()
    {
        var document = new Document { Title = "Report" };

        Assert.IsAssignableFrom<ISoftDeletable>(document);
        Assert.False(document.IsDeleted);
        Assert.Null(document.DeletedAt);
    }

    [Fact]
    public void Delete_MarksTheEntityDeleted_AndKeepsTheFirstTime()
    {
        var document = new Document { Title = "Report" };
        var deletedAt = DateTimeOffset.UtcNow;

        document.Delete(deletedAt);
        document.Delete(deletedAt.AddHours(1));

        Assert.True(document.IsDeleted);
        Assert.Equal(deletedAt, document.DeletedAt);
    }

    [Fact]
    public void Restore_BringsTheEntityBack()
    {
        var document = new Document { Title = "Report" };
        document.Delete(DateTimeOffset.UtcNow);

        document.Restore();

        Assert.False(document.IsDeleted);
        Assert.Null(document.DeletedAt);
    }
}

[Entity, SoftDeletable]
public partial class Document
{
    // Public constructor for testing
    public Document()
    {
    }

    public string Title { get; set; } = string.Empty;
}
