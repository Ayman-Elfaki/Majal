namespace Majal.FunctionalTests;

public class SortableFunctionalTests
{
    [Fact]
    public void MoveTo_SetsTheSortOrder()
    {
        var step = new Step { Name = "Step 1" };

        step.MoveTo(3);

        Assert.IsAssignableFrom<ISortable>(step);
        Assert.Equal(3, step.SortOrder);
    }

    [Fact]
    public void MoveTo_RejectsANegativeSortOrder()
    {
        var step = new Step { Name = "Step 1" };

        Assert.Equal("negative", Assert.Throws<DomainException>(() => step.MoveTo(-1)).Code);
    }
}

[Entity, Sortable]
public partial class Step
{
    // Public constructor for testing
    public Step()
    {
    }

    public string Name { get; set; } = string.Empty;
}
