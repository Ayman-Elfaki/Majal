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

    public void Add(string product)
    {
        _lines.Add(BasketLine.For(product));
        Touch();
    }
}

[Entity]
public sealed partial class BasketLine
{
    public string Product { get; private set; } = string.Empty;

    public static BasketLine For(string product) => new() { Product = product };
}
