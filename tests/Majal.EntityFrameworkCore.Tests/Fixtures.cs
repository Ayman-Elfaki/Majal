namespace Majal.EntityFrameworkCore.Tests;

[Entity, SoftDeletable]
public partial class Note
{
    // Public constructor for testing
    public Note()
    {
    }

    public string Text { get; set; } = string.Empty;
}

[Entity, Auditable]
public partial class LogEntry
{
    // Public constructor for testing
    public LogEntry()
    {
    }

    public string Message { get; set; } = string.Empty;
}

[Entity, Translatable<string>]
public partial class Article
{
    // Public constructor for testing
    public Article()
    {
    }

    public string Title { get; set; } = string.Empty;
}

[ValueObject<string>]
public readonly partial struct Email
{
    internal const int MaxLength = 100;
}

public enum CustomerTier
{
    Standard,
    Premium,
    Vip
}

[ValueObject<CustomerTier>]
public readonly partial struct Tier;

[Entity]
public partial class Customer
{
    // Public constructor for testing
    public Customer()
    {
    }

    public required Email Email { get; set; }
    public Tier Tier { get; set; } = Tier.Standard;
}

[Entity<int>, Sortable]
public partial class Todo
{
    // Public constructor for testing
    public Todo()
    {
    }

    public string Title { get; set; } = string.Empty;

    public static Todo Create(string title, int sortOrder)
    {
        var todo = new Todo { Title = title };
        todo.MoveTo(sortOrder);
        return todo;
    }
}

[Entity<string>, Sortable]
public partial class TaggedTodo
{
    // Public constructor for testing
    public TaggedTodo()
    {
    }

    public string Title { get; set; } = string.Empty;
}
public sealed record BasketOpened(Guid BasketId) : IDomainEvent;

[Entity, Aggregate, Auditable]
public sealed partial class Basket
{
    private readonly List<BasketLine> _lines = [];

    public string Owner { get; private set; } = string.Empty;

    public IReadOnlyList<BasketLine> Lines => _lines;

    public static Basket Open(string owner)
    {
        var basket = new Basket { Owner = owner };
        basket.Raise(new BasketOpened(basket.Id));
        return basket;
    }

    public void Rename(string owner) => Owner = owner;

    public BasketLine Add(string product)
    {
        var line = BasketLine.For(product);
        _lines.Add(line);
        Touch();
        return line;
    }

    // Only for the test that shows a failed save keeps the touched marker: real methods call Touch().
    public void UndoLastLineWithoutTouching() => _lines.RemoveAt(_lines.Count - 1);

    public const int MaxLines = 3;

    // Checked on every save of a changed basket, so neither Rename nor Add needs to repeat it.
    partial void EnsureInvariants()
    {
        Guard.NotBlank(Owner, nameof(Owner), "basket_owner_required");
        Guard.Against(_lines.Count > MaxLines, $"A basket holds at most {MaxLines} lines.", "basket_too_many_lines");
    }
}

[Entity]
public sealed partial class BasketLine
{
    public string Product { get; private set; } = string.Empty;

    public static BasketLine For(string product) => new() { Product = product };
}
