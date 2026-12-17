namespace Majal.FunctionalTests;

public class AuditableFunctionalTests
{
    [Fact]
    public void StampCreated_SetsBothTimestamps()
    {
        var comment = new Comment { Text = "Hello" };
        var now = DateTimeOffset.UtcNow;

        ((IAuditable)comment).StampCreated(now);

        Assert.Equal(now, comment.CreatedAt);
        Assert.Equal(now, comment.UpdatedAt);
    }

    [Fact]
    public void StampUpdated_MovesOnlyUpdatedAt()
    {
        var comment = new Comment { Text = "Hello" };
        var createdAt = DateTimeOffset.UtcNow;
        var updatedAt = createdAt.AddMinutes(5);

        ((IAuditable)comment).StampCreated(createdAt);
        ((IAuditable)comment).StampUpdated(updatedAt);

        Assert.Equal(createdAt, comment.CreatedAt);
        Assert.Equal(updatedAt, comment.UpdatedAt);
    }

    [Fact]
    public void Timestamps_CannotBeSetByCallers()
    {
        Assert.False(typeof(Comment).GetProperty(nameof(Comment.CreatedAt))!.SetMethod!.IsPublic);
        Assert.False(typeof(Comment).GetProperty(nameof(Comment.UpdatedAt))!.SetMethod!.IsPublic);
    }
}

[Entity, Auditable]
public partial class Comment
{
    // Public constructor for testing
    public Comment()
    {
    }

    public string Text { get; set; } = string.Empty;
}
