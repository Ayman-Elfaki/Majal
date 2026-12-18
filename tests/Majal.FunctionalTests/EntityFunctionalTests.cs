namespace Majal.FunctionalTests;

/// <summary>An append-only log row, built with an object initializer: it declares its own public constructor.</summary>
[Entity]
public sealed partial class SignInRecord
{
    public SignInRecord()
    {
    }

    public string? Email { get; init; }

    public bool Succeeded { get; init; }
}

public class EntityFunctionalTests
{
    [Fact]
    public void Entity_WithItsOwnPublicConstructor_IsBuiltWithAnObjectInitializer()
    {
        var record = new SignInRecord { Email = "a@example.com", Succeeded = true };

        Assert.Equal("a@example.com", record.Email);
        Assert.Equal(7, record.Id.Version);
        Assert.NotNull(typeof(SignInRecord).GetConstructor(Type.EmptyTypes));
        Assert.Single(typeof(SignInRecord).GetConstructors(System.Reflection.BindingFlags.Instance |
                                                           System.Reflection.BindingFlags.Public |
                                                           System.Reflection.BindingFlags.NonPublic));
    }

    [Fact]
    public void Entity_Equality_IsBasedOnId()
    {
        var id = Guid.CreateVersion7();
        var product1 = Product.WithId(id, "Laptop");
        var product2 = Product.WithId(id, "Mouse");
        var product3 = Product.WithId(Guid.CreateVersion7(), "Laptop");

        Assert.Equal(product1, product2);
        Assert.True(product1 == product2);
        Assert.NotEqual(product1, product3);
        Assert.False(product1 == product3);
    }

    [Fact]
    public void Entity_DefaultId_IsATimeOrderedGuidAssignedOnCreation()
    {
        var first = new Product();
        var second = new Product();

        Assert.NotEqual(Guid.Empty, first.Id);
        Assert.Equal(7, first.Id.Version);
        // UUID v7 ids are ordered by their millisecond timestamp; ids from the same millisecond have no set order.
        Assert.True(first.Id.ToString("N")[..12].CompareTo(second.Id.ToString("N")[..12]) <= 0);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Entity_IsNotEqualToAnEntityOfAnotherTypeWithTheSameId()
    {
        var customer = Customer.WithId(7);
        var vip = new VipCustomer(7);

        Assert.False(customer.Equals(vip));
        Assert.False(vip.Equals(customer));
    }

    [Fact]
    public void EntityWithGenericId_Works()
    {
        var customer1 = Customer.WithId(1, "Alice");
        var customer2 = Customer.WithId(1, "Bob");

        Assert.Equal(customer1, customer2);
        Assert.Equal(1, customer1.Id);
    }

    [Fact]
    public void Entity_GeneratesForeignKeyForNavigationProperty()
    {
        var customer = Customer.WithId(42, "Alice");
        var order = new Order
        {
            Customer = customer,
            CustomerId = customer.Id,
            OptionalCustomer = null,
            OptionalCustomerId = null
        };

        Assert.Equal(42, order.CustomerId);
        Assert.Null(order.OptionalCustomerId);

        order.OptionalCustomerId = 99;
        Assert.Equal(99, order.OptionalCustomerId);
    }

    [Fact]
    public void Entity_GeneratesForeignKeyForNavigationToDerivedType()
    {
        var vip = new VipCustomer(7) { Name = "Carol" };
        var shipment = new Shipment { Recipient = vip, RecipientId = vip.Id };

        Assert.Equal(7, shipment.RecipientId);
    }

    [Fact]
    public void DerivedEntity_GeneratesForeignKeysForOwnNavigationProperties()
    {
        var vip = new VipCustomer { Name = "Carol", Manager = Customer.WithId(3), ManagerId = 3 };

        Assert.Equal(3, vip.ManagerId);
    }

    [Fact]
    public void Entity_ImplementsIEquatable_AndWorksWithHashBasedCollections()
    {
        var id = Guid.CreateVersion7();
        var product1 = Product.WithId(id, "Laptop");
        var product2 = Product.WithId(id, "Laptop (renamed)");
        var product3 = Product.WithId(Guid.CreateVersion7(), "Mouse");

        Assert.IsAssignableFrom<IEquatable<Product>>(product1);
        Assert.True(product1.Equals(product2));
        Assert.False(product1.Equals((Product?)null));
        Assert.Equal(product1.GetHashCode(), product2.GetHashCode());

        var set = new HashSet<Product> { product1 };
        Assert.Contains(product2, set);
        Assert.DoesNotContain(product3, set);
    }

    [Fact]
    public void Entity_CompareToObject_ThrowsOnMismatchedType_AndReturnsOneForNull()
    {
        var customer = Customer.WithId(5);

        Assert.Equal(1, customer.CompareTo((object?)null));
        Assert.Throws<ArgumentException>(() => customer.CompareTo("not a customer"));
    }

    [Fact]
    public void Entity_OrderingOperators_CompareByIdAndHandleNulls()
    {
        var c1 = Customer.WithId(1);
        var c2 = Customer.WithId(2);
        var c2Copy = Customer.WithId(2);
        Customer? none = null;
        Customer? otherNone = null;

        Assert.True(c1 < c2);
        Assert.True(c1 <= c2);
        Assert.True(c2 <= c2Copy);
        Assert.True(c2 > c1);
        Assert.True(c2 >= c1);
        Assert.True(c2 >= c2Copy);

        Assert.True(none < c1);
        Assert.True(none <= c1);
        Assert.True(none <= otherNone);
        Assert.True(none >= otherNone);
        Assert.False(none < otherNone);
        Assert.False(none > otherNone);
        Assert.True(c1 > none);
        Assert.True(c1 >= none);
    }
}

public partial class VipCustomer : Customer
{
    public VipCustomer()
    {
    }

    public VipCustomer(int id) => Id = id;

    public Customer Manager { get; set; } = default!;
}

[Entity<int>]
public partial class Shipment
{
    public Shipment()
    {
    }

    public VipCustomer Recipient { get; set; } = default!;
}

[Entity]
public partial class Product
{
    // Public constructor for testing
    public Product()
    {
    }

    public string Name { get; set; } = string.Empty;

    public static Product WithId(Guid id, string name) => new() { Id = id, Name = name };
}

[Entity<int>]
public partial class Customer
{
    // Public constructor for testing
    public Customer()
    {
    }

    public string Name { get; set; } = string.Empty;

    public static Customer WithId(int id, string name = "") => new() { Id = id, Name = name };
}

[Entity<int>]
public partial class Order
{
    public Order()
    {
    }

    public Customer Customer { get; set; } = default!;
    public Customer? OptionalCustomer { get; set; }
}

[Entity<int>(GenerateForeignKeys = false)]
public partial class Invoice
{
    public Invoice()
    {
    }

    public Customer Customer { get; set; } = default!;
}