using Microsoft.CodeAnalysis;

namespace Majal.DataTransferObjects.Tests;

/// <summary>
/// Unit tests for <c>[DtoFor&lt;T&gt;]</c>. Each test runs every Majal generator, checks the generated DTO text and, unless
/// the test is about a diagnostic, that the output compiles with no warnings.
/// </summary>
public class DtoForGeneratorUnitTest
{
    private const string Money =
        """
        using Majal;

        [ValueObject]
        public partial class Money
        {
            public decimal Amount { get; private set; }
            public string Currency { get; private set; } = "";

            public static Money Create(decimal amount, string currency) => new() { Amount = amount, Currency = currency };

            private System.Collections.Generic.IEnumerable<object?> GetEqualityComponents()
            {
                yield return Amount;
                yield return Currency;
            }
        }
        """;

    private const string Orders =
        """
        using Majal;
        using System.Collections.Generic;

        [Entity, Aggregate]
        public partial class Customer
        {
            public string Name { get; private set; } = "";
            public static Customer Create(string name) => new() { Name = name };
        }

        [Entity]
        public partial class OrderLine
        {
            public string Product { get; private set; } = "";
            public int Quantity { get; private set; }
            public static OrderLine Create(string product, int quantity) => new() { Product = product, Quantity = quantity };
        }

        [Entity, Aggregate]
        public partial class Order
        {
            public Customer Customer { get; private set; } = null!;
            public List<OrderLine> Lines { get; private set; } = [];
            public static Order Create(Customer customer, List<OrderLine> lines) => new() { Customer = customer, Lines = lines };
        }
        """;

    private const string Tree =
        """
        using Majal;

        [Entity]
        public partial class Node
        {
            public string Name { get; private set; } = "";
            public Node? Parent { get; private set; }
            public static Node Create(string name, Node? parent) => new() { Name = name, Parent = parent };
        }
        """;

    private const string Payments =
        """
        using Majal;

        [Entity]
        public abstract partial class Payment
        {
            public decimal Amount { get; protected set; }
        }

        public partial class CardPayment : Payment
        {
            public string Last4 { get; private set; } = "";
            public static CardPayment Create(decimal amount, string last4) => new() { Amount = amount, Last4 = last4 };
        }

        public partial class CashPayment : Payment
        {
            public static CashPayment Create(decimal amount) => new() { Amount = amount };
        }
        """;

    // ---------------------------------------------------------------- basics

    [Fact]
    public void StringMembers_CarryTheSourceDeclaredLength()
    {
        var dto = DtoHarness.Run(
            """
            using Majal;
            using System.ComponentModel.DataAnnotations;

            public abstract class Named
            {
                protected const int MaxNameLength = 120;
            }

            [Entity]
            public partial class Branch : Named
            {
                public const int MaxSlugLength = 80;
                public string Name { get; private set; } = string.Empty;
                public string Slug { get; private set; } = string.Empty;
                [StringLength(256)] public string? Email { get; private set; }
                public string Notes { get; private set; } = string.Empty;
                public int MaxGuests { get; private set; }

                public static Branch Create(string name, string slug, string? email, string notes, int maxGuests) => new Branch();
            }

            [DtoFor<Branch>]
            public partial record BranchDto;
            """).Clean().Dto("BranchDto");

        Assert.Contains("[global::System.ComponentModel.DataAnnotations.StringLength(120)]\n    public required string Name", dto);
        Assert.Contains("[global::System.ComponentModel.DataAnnotations.StringLength(80)]\n    public required string Slug", dto);
        Assert.Contains("[global::System.ComponentModel.DataAnnotations.StringLength(256)]", dto);
        Assert.Equal(3, dto.Split("StringLength(").Length - 1);
    }

    [Fact]
    public void SimpleEntity_GeneratesPropertiesAndAllMappings()
    {
        var dto = DtoHarness.Run(
            """
            using Majal;
            using System.Collections.Generic;

            [Entity]
            public partial class User
            {
                public string Name { get; private set; } = "";
                public int Age { get; private set; }
                public List<string> Tags { get; private set; } = [];
                public static User Create(string name, int age, List<string> tags) => new() { Name = name, Age = age, Tags = tags };
            }

            [DtoFor<User>]
            public partial record UserDto;
            """).Clean().Dto("UserDto");

        Assert.Contains("partial record UserDto\n{", dto);
        Assert.Contains("public required string Name { get; init; }", dto);
        Assert.Contains("public required int Age { get; init; }", dto);
        Assert.Contains("public required global::System.Collections.Generic.IReadOnlyList<string> Tags { get; init; }", dto);
        Assert.Contains("public static UserDto FromEntity(global::User source) =>", dto);
        Assert.Contains("public static UserDto? FromEntityOrDefault(global::User? source) =>", dto);
        Assert.Contains("Expression<global::System.Func<global::User, UserDto>> Projection =>", dto);
        Assert.Contains("Tags = global::System.Linq.Enumerable.ToList(source.Tags),", dto);
        Assert.Contains("public global::User ToEntity() =>", dto);
        Assert.Contains("name: this.Name,", dto);
    }

    [Fact]
    public void IncludedId_IsMappedButNotPassedToFactory()
    {
        var dto = DtoHarness.Run(
            """
            using Majal;

            [Entity]
            public partial class User
            {
                public string Name { get; private set; } = "";
                public static User Create(string name) => new() { Name = name };
            }

            [DtoFor<User>]
            [DtoInclude("Id")]
            public partial record UserDto;
            """).Clean().Dto("UserDto");

        Assert.Contains("Id { get; init; }", dto);
        Assert.Contains("Id = source.Id,", dto);
        Assert.DoesNotContain("id: this.Id", dto);
    }

    [Fact]
    public void PlainClass_WithFactory_IsSupported()
    {
        var dto = DtoHarness.Run(
            """
            using Majal;

            public class Settings
            {
                public string Theme { get; private set; } = "";
                public static Settings Create(string theme) => new() { Theme = theme };
            }

            [DtoFor<Settings>]
            public partial record SettingsDto;
            """).Clean().Dto("SettingsDto");

        Assert.Contains("public required string Theme { get; init; }", dto);
        Assert.Contains("global::Settings.Create(", dto);
    }

    [Fact]
    public void DtoInsideContainer_IsWrittenInsideIt()
    {
        var dto = DtoHarness.Run(
            """
            using Majal;

            namespace App;

            [Entity]
            public partial class User
            {
                public string Name { get; private set; } = "";
                public static User Create(string name) => new() { Name = name };
            }

            public static partial class Outer
            {
                [DtoFor<User>]
                public partial record UserDto;
            }
            """).Clean().Dto("UserDto");

        Assert.Contains("namespace App;", dto);
        Assert.Contains("partial class Outer\n{", dto);
        Assert.Contains("    partial record UserDto\n    {", dto);
    }

    [Fact]
    public void GenericDto_IsSupported()
    {
        var run = DtoHarness.Run(
            """
            using Majal;

            [Entity]
            public partial class User
            {
                public string Name { get; private set; } = "";
                public static User Create(string name) => new() { Name = name };
            }

            [DtoFor<User>]
            public partial record UserDto<TMeta>
            {
                public TMeta? Meta { get; init; }
            }
            """).Clean();

        var dto = Assert.Single(run.DtoFiles).ToString();
        Assert.Contains("partial record UserDto<TMeta>", dto);
    }

    [Fact]
    public void CollectionKinds_MapToReadOnlyListAndBack()
    {
        var dto = DtoHarness.Run(
            """
            using Majal;
            using System.Collections.Generic;

            [Entity]
            public partial class Bag
            {
                public string[] Array { get; private set; } = [];
                public IReadOnlyList<int> List { get; private set; } = [];
                public HashSet<string> Set { get; private set; } = [];
                public IEnumerable<int> Sequence { get; private set; } = [];
                public static Bag Create(string[] array, IReadOnlyList<int> list, HashSet<string> set, IEnumerable<int> sequence) =>
                    new() { Array = array, List = list, Set = set, Sequence = sequence };
            }

            [DtoFor<Bag>]
            public partial record BagDto;
            """).Clean().Dto("BagDto");

        Assert.Contains("IReadOnlyList<string> Array { get; init; }", dto);
        Assert.Contains("IReadOnlyList<int> List { get; init; }", dto);
        Assert.Contains("IReadOnlyList<string> Set { get; init; }", dto);
        Assert.Contains("IReadOnlyList<int> Sequence { get; init; }", dto);
        Assert.Contains("global::System.Linq.Enumerable.ToArray(this.Array)", dto);
        Assert.Contains("global::System.Linq.Enumerable.ToHashSet(this.Set)", dto);
    }

    [Fact]
    public void XmlDocs_AreCopiedFromFactory()
    {
        var dto = DtoHarness.Run(
            """
            using Majal;

            [Entity]
            public partial class User
            {
                public string Email { get; private set; } = "";

                /// <summary>
                /// Create a user
                /// </summary>
                /// <param name="email">the user email</param>
                public static User Create(string email) => new() { Email = email };
            }

            [DtoFor<User>]
            public partial record UserDto;
            """).Clean().Dto("UserDto");

        Assert.Contains("/// <summary>\n/// Create a user\n/// </summary>\npartial record UserDto", dto);
        Assert.Contains("    /// <summary>\n    /// the user email\n    /// </summary>\n    public required string Email", dto);
    }

    // ---------------------------------------------------------------- value objects and aggregates

    [Fact]
    public void SingleValueObject_IsUnwrapped()
    {
        var dto = DtoHarness.Run(
            """
            using Majal;

            [ValueObject<string>]
            public partial struct Email;

            [Entity]
            public partial class User
            {
                public Email Email { get; private set; }
                public Email? Backup { get; private set; }
                public static User Create(Email email, Email? backup) => new() { Email = email, Backup = backup };
            }

            [DtoFor<User>]
            public partial record UserDto;
            """).Clean().Dto("UserDto");

        Assert.Contains("public required string Email { get; init; }", dto);
        Assert.Contains("public string? Backup { get; init; }", dto);
        Assert.Contains("Email = source.Email.Value,", dto);
        Assert.Contains("global::Email.Create(this.Email)", dto);
        Assert.Contains("Backup = source.Backup", dto);
    }

    [Fact]
    public void Aggregate_IsReferencedById_AndBecomesToEntityParameter()
    {
        var run = DtoHarness.Run(Orders,
            """
            using Majal;

            [DtoFor<Order>]
            public partial record OrderDto;
            """);

        var dto = run.Dto("OrderDto");
        Assert.Contains("CustomerId { get; init; }", dto);
        Assert.Contains("CustomerId = source.Customer.Id,", dto);
        Assert.Contains("public global::Order ToEntity(global::Customer customer) =>", dto);
        Assert.Single(run.Reported("MJ108"));
        Assert.Empty(run.Errors);
    }

    [Fact]
    public void AssemblyIdDefault_IsUsedForAggregateIds()
    {
        var dto = DtoHarness.Run(Orders,
            """
            using Majal;

            [assembly: EntityOptions(DefaultIdType = typeof(long))]

            [DtoFor<Order>(Directions = MapDirection.ToDto)]
            public partial record OrderDto;
            """).Clean().Dto("OrderDto");

        Assert.Contains("public required long CustomerId { get; init; }", dto);
    }

    [Fact]
    public void Flatten_InlinesValueObjectMembers()
    {
        var dto = DtoHarness.Run(Money,
            """
            using Majal;

            [Entity]
            public partial class Product
            {
                public string Name { get; private set; } = "";
                public Money Price { get; private set; } = null!;
                public static Product Create(string name, Money price) => new() { Name = name, Price = price };
            }

            [DtoFor<Product>]
            [DtoFlatten<Money>]
            public partial record ProductDto;
            """).Clean().Dto("ProductDto");

        Assert.Contains("public required decimal PriceAmount { get; init; }", dto);
        Assert.Contains("public required string PriceCurrency { get; init; }", dto);
        Assert.Contains("PriceAmount = source.Price.Amount,", dto);
        Assert.Contains("global::Money.Create(", dto);
    }

    [Fact]
    public void CompositeValueObject_GetsSharedNestedDto()
    {
        var run = DtoHarness.Run(Money,
            """
            using Majal;

            [Entity]
            public partial class Product
            {
                public Money Price { get; private set; } = null!;
                public static Product Create(Money price) => new() { Price = price };
            }

            [DtoFor<Product>]
            public partial record ProductDto;
            """).Clean();

        var product = run.Dto("ProductDto");
        var money = run.Dto("MoneyDto");
        Assert.Contains("public required global::MoneyDto Price { get; init; }", product);
        Assert.Contains("public static MoneyDto FromValueObject(global::Money source) =>", money);
        Assert.Contains("public global::Money ToValueObject() =>", money);
    }

    // ---------------------------------------------------------------- nested DTOs

    [Fact]
    public void NestedEntity_GetsSharedDtoBesideRoot()
    {
        var run = DtoHarness.Run(Orders,
            """
            using Majal;

            namespace Api
            {
                [DtoFor<global::Order>]
                public partial record OrderDto;

                [DtoFor<global::Order>(Directions = MapDirection.ToDto)]
                public partial record OrderSummaryDto;
            }
            """);

        Assert.Empty(run.Errors);
        var line = run.Dto("Api.OrderLineDto");
        Assert.Contains("namespace Api;", line);
        Assert.Contains("public partial record OrderLineDto", line);
        Assert.Contains("IReadOnlyList<global::Api.OrderLineDto> Lines", run.Dto("Api.OrderDto"));
        Assert.Contains("IReadOnlyList<global::Api.OrderLineDto> Lines", run.Dto("Api.OrderSummaryDto"));
    }

    [Fact]
    public void NestedEntity_ReusesDeclaredDto()
    {
        var run = DtoHarness.Run(Orders,
            """
            using Majal;

            [DtoFor<OrderLine>]
            public partial record LineDto;

            [DtoFor<Order>]
            public partial record OrderDto;
            """);

        Assert.Empty(run.Errors);
        Assert.False(run.HasDto("OrderLineDto"));
        Assert.Contains("IReadOnlyList<global::LineDto> Lines", run.Dto("OrderDto"));
    }

    [Fact]
    public void DtoMember_Dto_PicksNestedDto()
    {
        var run = DtoHarness.Run(Orders,
            """
            using Majal;

            [DtoFor<OrderLine>]
            public partial record LineDto;

            [DtoFor<OrderLine>]
            public partial record OtherLineDto;

            [DtoFor<Order>]
            [DtoMember("Lines", Dto = typeof(OtherLineDto))]
            public partial record OrderDto;
            """);

        Assert.Empty(run.Errors);
        Assert.Empty(run.Reported("MJ106"));
        Assert.Contains("IReadOnlyList<global::OtherLineDto> Lines", run.Dto("OrderDto"));
    }

    [Fact]
    public void AmbiguousDeclaredDtos_ReportMJ106()
    {
        var run = DtoHarness.Run(Orders,
            """
            using Majal;

            [DtoFor<OrderLine>]
            public partial record LineDto;

            [DtoFor<OrderLine>]
            public partial record OtherLineDto;

            [DtoFor<Order>]
            public partial record OrderDto;
            """);

        Assert.Single(run.Reported("MJ106"));
    }

    [Fact]
    public void PerRootMode_NestsDtoInsideRoot()
    {
        var run = DtoHarness.Run(Orders,
            """
            using Majal;

            namespace Api
            {
                [DtoFor<global::Order>(NestedDtos = NestedDtoMode.PerRoot)]
                public partial record OrderDto;
            }
            """);

        Assert.Empty(run.Errors);
        var line = run.Dto("Api.OrderDto.OrderDtoOrderLineDto");
        Assert.Contains("partial record OrderDto\n{", line);
        Assert.Contains("IReadOnlyList<global::Api.OrderDto.OrderDtoOrderLineDto> Lines", run.Dto("Api.OrderDto"));
    }

    [Fact]
    public void Prefix_AppliesToImplicitDtos()
    {
        var run = DtoHarness.Run(Orders,
            """
            using Majal;

            [DtoFor<Order>(Prefix = "Admin")]
            public partial record OrderDto;
            """);

        Assert.Empty(run.Errors);
        Assert.Contains("IReadOnlyList<global::AdminOrderLineDto> Lines", run.Dto("OrderDto"));
        Assert.True(run.HasDto("AdminOrderLineDto"));
    }

    [Fact]
    public void OwnConfig_DoesNotLeakIntoNestedDtos()
    {
        var run = DtoHarness.Run(Orders,
            """
            using Majal;

            [DtoFor<Order>]
            [DtoIgnore("Quantity")]
            public partial record OrderDto;
            """);

        Assert.Contains("Quantity { get; init; }", run.Dto("OrderLineDto"));
        Assert.Single(run.Reported("MJ107"));
    }

    [Fact]
    public void DottedIgnore_ReachesNestedDto()
    {
        var run = DtoHarness.Run(
            """
            using Majal;

            [Entity]
            public partial class Address
            {
                public string Street { get; private set; } = "";
                public string City { get; private set; } = "";
                public static Address Create(string street, string city) => new() { Street = street, City = city };
            }

            [Entity]
            public partial class User
            {
                public Address Address { get; private set; } = null!;
                public static User Create(Address address) => new() { Address = address };
            }

            [DtoFor<User>]
            [DtoIgnore("Address.City")]
            public partial record UserDto;
            """);

        Assert.Empty(run.Errors);
        var address = run.Dto("AddressDto");
        Assert.DoesNotContain("City { get; init; }", address);
        Assert.Contains("public global::Address ToEntity(string city) =>", address);
        Assert.Contains("public global::User ToEntity(global::Address address) =>", run.Dto("UserDto"));
    }

    [Fact]
    public void TypeRules_CascadeIntoNestedDtos()
    {
        var run = DtoHarness.Run(Money,
            """
            using Majal;
            using System.Collections.Generic;

            [Entity]
            public partial class Line
            {
                public Money Price { get; private set; } = null!;
                public static Line Create(Money price) => new() { Price = price };
            }

            [Entity]
            public partial class Cart
            {
                public List<Line> Lines { get; private set; } = [];
                public static Cart Create(List<Line> lines) => new() { Lines = lines };
            }

            [DtoFor<Cart>]
            [DtoFlatten<Money>]
            public partial record CartDto;
            """).Clean();

        Assert.Contains("PriceAmount { get; init; }", run.Dto("LineDto"));
        Assert.False(run.HasDto("MoneyDto"));
    }

    [Fact]
    public void ImplicitNameCollision_ReportsMJ104()
    {
        var run = DtoHarness.Run(
            """
            using Majal;

            namespace A
            {
                [Entity]
                public partial class Item
                {
                    public string Name { get; private set; } = "";
                    public static Item Create(string name) => new() { Name = name };
                }
            }

            namespace B
            {
                [Entity]
                public partial class Item
                {
                    public int Count { get; private set; }
                    public static Item Create(int count) => new() { Count = count };
                }
            }

            [Entity]
            public partial class Holder
            {
                public A.Item First { get; private set; } = null!;
                public B.Item Second { get; private set; } = null!;
                public static Holder Create(A.Item first, B.Item second) => new() { First = first, Second = second };
            }

            [DtoFor<Holder>]
            public partial record HolderDto;
            """);

        Assert.Single(run.Reported("MJ104"));
        Assert.DoesNotContain(run.Errors, e => e.Id.StartsWith("CS", StringComparison.Ordinal));
        Assert.Contains("public global::Holder ToEntity(global::B.Item second) =>", run.Dto("HolderDto"));
    }

    // ---------------------------------------------------------------- cycles

    [Fact]
    public void SelfCycle_IsCutAndReported()
    {
        var run = DtoHarness.Run(Tree,
            """
            using Majal;

            [DtoFor<Node>]
            public partial record NodeDto;
            """);

        Assert.NotEmpty(run.Reported("MJ103"));
        Assert.Contains("Parent = default!,", run.Dto("NodeDto"));
    }

    [Fact]
    public void SelfCycle_AsIdBreaksIt()
    {
        var dto = DtoHarness.Run(Tree,
            """
            using Majal;

            [DtoFor<Node>(Directions = MapDirection.ToDto)]
            [DtoMember("Parent", AsId = true)]
            public partial record NodeDto;
            """).Clean().Dto("NodeDto");

        Assert.Contains("ParentId { get; init; }", dto);
        Assert.DoesNotContain("NodeDto? Parent", dto);
    }

    [Fact]
    public void SelfCycle_IgnoreBreaksIt()
    {
        var dto = DtoHarness.Run(Tree,
            """
            using Majal;

            [DtoFor<Node>]
            [DtoIgnore("Parent")]
            public partial record NodeDto;
            """).Dto("NodeDto");

        Assert.DoesNotContain("Parent {", dto);
        Assert.Contains("public global::Node ToEntity(global::Node? parent) =>", dto);
    }

    [Fact]
    public void MutualCycle_IsReported()
    {
        var run = DtoHarness.Run(
            """
            using Majal;

            [Entity]
            public partial class Parent
            {
                public Child Child { get; private set; } = null!;
                public static Parent Create(Child child) => new() { Child = child };
            }

            [Entity]
            public partial class Child
            {
                public Parent Parent { get; private set; } = null!;
                public static Child Create(Parent parent) => new() { Parent = parent };
            }

            [DtoFor<Parent>]
            public partial record ParentDto;
            """);

        var cycle = Assert.Single(run.Reported("MJ103"));
        Assert.Contains("ParentDto.Child", cycle.GetMessage());
    }

    [Fact]
    public void ReverseOnlyRecursion_HasNoCycle()
    {
        var run = DtoHarness.Run(Tree,
            """
            using Majal;

            [DtoFor<Node>(Directions = MapDirection.ToEntity)]
            public partial record NodeDto;
            """);

        Assert.Empty(run.Reported("MJ103"));
        Assert.Empty(run.Errors);
    }

    // ---------------------------------------------------------------- polymorphism

    [Fact]
    public void AbstractSource_GeneratesPolymorphicDto()
    {
        var run = DtoHarness.Run(Payments,
            """
            using Majal;

            [DtoFor<Payment>]
            public partial record PaymentDto;
            """);

        Assert.Empty(run.Errors);
        var dto = run.Dto("PaymentDto");
        Assert.Contains("JsonPolymorphic", dto);
        Assert.Contains("JsonDerivedType(typeof(global::PaymentDto.CardPaymentDto)", dto);
        Assert.Contains("public required decimal Amount { get; init; }", dto);
        Assert.Contains("public partial record CardPaymentDto : global::PaymentDto", dto);
        Assert.Contains("global::CardPayment derived => global::PaymentDto.CardPaymentDto.FromEntity(derived),", dto);
        Assert.Contains("global::PaymentDto.CardPaymentDto derived => derived.ToEntity(),", dto);
        Assert.Contains("public new global::CardPayment ToEntity() =>", dto);
    }

    [Fact]
    public void AbstractSource_UsedAsMember_GetsPolymorphicNestedDto()
    {
        var run = DtoHarness.Run(Payments,
            """
            using Majal;

            [Entity]
            public partial class Checkout
            {
                public Payment Payment { get; private set; } = null!;
                public static Checkout Create(Payment payment) => new() { Payment = payment };
            }

            [DtoFor<Checkout>]
            public partial record CheckoutDto;
            """);

        Assert.Empty(run.Errors);
        Assert.Contains("public required global::PaymentDto Payment { get; init; }", run.Dto("CheckoutDto"));
        Assert.Contains("CardPaymentDto", run.Dto("PaymentDto"));
    }

    [Fact]
    public void Polymorphic_OwnConfigAppliesToDerivedDtos()
    {
        var run = DtoHarness.Run(Payments,
            """
            using Majal;

            [DtoFor<Payment>(Directions = MapDirection.ToDto)]
            [DtoIgnore("Last4")]
            public partial record PaymentDto;
            """);

        Assert.Empty(run.Errors);
        Assert.DoesNotContain("Last4", run.Dto("PaymentDto"));
    }

    // ---------------------------------------------------------------- configuration

    [Fact]
    public void Ignore_BecomesToEntityParameter()
    {
        var run = DtoHarness.Run(
            """
            using Majal;

            [Entity]
            public partial class User
            {
                public string Name { get; private set; } = "";
                public string Secret { get; private set; } = "";
                public int Age { get; private set; }
                public static User Create(string name, string secret, int age) => new() { Name = name, Secret = secret, Age = age };
            }

            [DtoFor<User>]
            [DtoIgnore("Secret", "Age")]
            public partial record UserDto;
            """);

        var dto = run.Dto("UserDto");
        Assert.DoesNotContain("Secret {", dto);
        Assert.DoesNotContain("Age {", dto);
        Assert.Contains("public global::User ToEntity(string secret, int age) =>", dto);
        Assert.Empty(run.Errors);
    }

    [Fact]
    public void IgnoreOnSourceMember_AppliesEverywhere()
    {
        var dto = DtoHarness.Run(
            """
            using Majal;

            [Entity]
            public partial class User
            {
                public string Name { get; private set; } = "";
                [DtoIgnore] public string Hash { get; private set; } = "";
                public static User Create(string name) => new() { Name = name };
            }

            [DtoFor<User>]
            public partial record UserDto;
            """).Clean().Dto("UserDto");

        Assert.DoesNotContain("Hash", dto);
    }

    [Fact]
    public void IgnoreType_SkipsMembersOfThatType()
    {
        var dto = DtoHarness.Run(Money,
            """
            using Majal;

            [Entity]
            public partial class Product
            {
                public string Name { get; private set; } = "";
                public Money Price { get; private set; } = null!;
                public static Product Create(string name, Money price) => new() { Name = name, Price = price };
            }

            [DtoFor<Product>(Directions = MapDirection.ToDto)]
            [DtoIgnoreType<Money>]
            public partial record ProductDto;
            """).Clean().Dto("ProductDto");

        Assert.DoesNotContain("Price", dto);
    }

    [Fact]
    public void Nullable_Override_ChangesPropertyAndReverse()
    {
        var dto = DtoHarness.Run(
            """
            using Majal;

            [Entity]
            public partial class User
            {
                public string Name { get; private set; } = "";
                public int Age { get; private set; }
                public static User Create(string name, int age) => new() { Name = name, Age = age };
            }

            [DtoFor<User>]
            [DtoMember("Name", Nullable = true)]
            [DtoMember("Age", Nullable = true)]
            public partial record UserDto;
            """).Clean().Dto("UserDto");

        Assert.Contains("public string? Name { get; init; }", dto);
        Assert.Contains("public int? Age { get; init; }", dto);
        Assert.Contains("this.Name!", dto);
        Assert.Contains("this.Age.GetValueOrDefault()", dto);
    }

    [Fact]
    public void MapFrom_ReadsDottedPath()
    {
        var dto = DtoHarness.Run(Orders,
            """
            using Majal;

            [DtoFor<Order>(Directions = MapDirection.ToDto)]
            [DtoMember("CustomerName", MapFrom = "Customer.Name")]
            public partial record OrderDto
            {
                public string CustomerName { get; init; } = "";
            }
            """).Clean().Dto("OrderDto");

        Assert.Contains("CustomerName = source.Customer.Name,", dto);
    }

    [Fact]
    public void Using_CallsConverter()
    {
        var dto = DtoHarness.Run(
            """
            using Majal;

            [Entity]
            public partial class User
            {
                public string Name { get; private set; } = "";
                public static User Create(string name) => new() { Name = name };
            }

            [DtoFor<User>(Directions = MapDirection.ToDto)]
            [DtoMember("Name", Using = typeof(Upper))]
            public partial record UserDto;

            public static class Upper
            {
                public static string Convert(string value) => value.ToUpperInvariant();
            }
            """).Clean().Dto("UserDto");

        Assert.Contains("Name = global::Upper.Convert(source.Name),", dto);
    }

    [Fact]
    public void NameMatching_IgnoreCase_MatchesMember()
    {
        var dto = DtoHarness.Run(
            """
            using Majal;

            [Entity]
            public partial class User
            {
                public string FULLNAME { get; private set; } = "";
                public static User Create(string fullName) => new() { FULLNAME = fullName };
            }

            [DtoFor<User>(NameMatching = NameMatchingStrategy.IgnoreCase)]
            public partial record UserDto;
            """).Clean().Dto("UserDto");

        Assert.Contains("FullName = source.FULLNAME,", dto);
    }

    [Fact]
    public void Include_AddsGeneratedMembers()
    {
        var dto = DtoHarness.Run(
            """
            using Majal;

            [Entity, Auditable]
            public partial class User
            {
                public string Name { get; private set; } = "";
                public static User Create(string name) => new() { Name = name };
            }

            [DtoFor<User>]
            [DtoInclude("CreatedAt")]
            public partial record UserDto;
            """).Clean().Dto("UserDto");

        Assert.Contains("CreatedAt { get; init; }", dto);
        Assert.Contains("CreatedAt = source.CreatedAt,", dto);
    }

    [Fact]
    public void UserDeclaredProperty_IsMapped()
    {
        var dto = DtoHarness.Run(
            """
            using Majal;

            [Entity]
            public partial class User
            {
                public string Name { get; private set; } = "";
                public string Nickname { get; private set; } = "";
                public static User Create(string name) => new() { Name = name };
            }

            [DtoFor<User>]
            public partial record UserDto
            {
                public string Nickname { get; init; } = "";
            }
            """).Clean().Dto("UserDto");

        Assert.Contains("Nickname = source.Nickname,", dto);
        Assert.DoesNotContain("string Nickname { get; init; }", dto);
    }

    [Fact]
    public void Directions_ToDtoOnly_OmitsToEntity()
    {
        var dto = DtoHarness.Run(
            """
            using Majal;

            [Entity]
            public partial class User
            {
                public string Name { get; private set; } = "";
                public static User Create(string name) => new() { Name = name };
            }

            [DtoFor<User>(Directions = MapDirection.ToDto)]
            public partial record UserDto;
            """).Clean().Dto("UserDto");

        Assert.Contains("FromEntity", dto);
        Assert.DoesNotContain("ToEntity", dto);
    }

    [Fact]
    public void Directions_ToEntityOnly_OmitsFromEntity()
    {
        var dto = DtoHarness.Run(
            """
            using Majal;

            [Entity]
            public partial class User
            {
                public string Name { get; private set; } = "";
                public static User Create(string name) => new() { Name = name };
            }

            [DtoFor<User>(Directions = MapDirection.ToEntity)]
            public partial record UserDto;
            """).Clean().Dto("UserDto");

        Assert.DoesNotContain("FromEntity", dto);
        Assert.Contains("ToEntity()", dto);
    }

    [Fact]
    public void AssemblyConfig_SetsFactoryMethodName()
    {
        var dto = DtoHarness.Run(
            """
            using Majal;

            [assembly: DtoConfig(FactoryMethod = "New")]

            [Entity]
            public partial class User
            {
                public string Name { get; private set; } = "";
                public static User New(string name) => new() { Name = name };
            }

            [DtoFor<User>]
            public partial record UserDto;
            """).Clean().Dto("UserDto");

        Assert.Contains("global::User.New(", dto);
    }

    [Fact]
    public void Translatable_LocaleIsToEntityParameter()
    {
        var run = DtoHarness.Run(
            """
            using Majal;

            [Entity, Translatable]
            public partial class Title
            {
                public string Text { get; private set; } = "";
                public static Title Create(string text) => new() { Text = text, Locale = "en" };
            }

            [DtoFor<Title>]
            public partial record TitleDto;
            """);

        Assert.Empty(run.Errors);
        Assert.Contains("Locale", run.Dto("TitleDto"));
    }

    // ---------------------------------------------------------------- diagnostics

    [Fact]
    public void MissingFactory_ReportsMJ101()
    {
        var run = DtoHarness.Run(
            """
            using Majal;

            [Entity]
            public partial class User
            {
                public string Name { get; private set; } = "";
            }

            [DtoFor<User>]
            public partial record UserDto;
            """);

        Assert.Single(run.Reported("MJ101"));
    }

    [Fact]
    public void UnsupportedParameter_ReportsMJ102_AndBecomesParameter()
    {
        var run = DtoHarness.Run(
            """
            using Majal;

            public sealed class Clock { }

            [Entity]
            public partial class User
            {
                public string Name { get; private set; } = "";
                public static User Create(string name, Clock clock) => new() { Name = name };
            }

            [DtoFor<User>]
            public partial record UserDto;
            """);

        Assert.Single(run.Reported("MJ102"));
        Assert.Contains("public global::User ToEntity(global::Clock clock) =>", run.Dto("UserDto"));
        Assert.Empty(run.Errors);
    }

    [Fact]
    public void UnmappedProperty_ReportsMJ105()
    {
        var run = DtoHarness.Run(
            """
            using Majal;

            [Entity]
            public partial class User
            {
                public static User Create(string name) => new();
            }

            [DtoFor<User>]
            public partial record UserDto;
            """);

        Assert.Single(run.Reported("MJ105"));
        Assert.Contains("Name = default!,", run.Dto("UserDto"));
    }

    [Fact]
    public void UnknownConfigMember_ReportsMJ107()
    {
        var run = DtoHarness.Run(
            """
            using Majal;

            [Entity]
            public partial class User
            {
                public string Name { get; private set; } = "";
                public static User Create(string name) => new() { Name = name };
            }

            [DtoFor<User>]
            [DtoIgnore("Nope")]
            [DtoMember("Missing", Nullable = true)]
            public partial record UserDto;
            """);

        Assert.Equal(2, run.Reported("MJ107").Count);
    }

    [Fact]
    public void NonPartialDto_ReportsMJ008()
    {
        var run = DtoHarness.Run(
            """
            using Majal;

            [Entity]
            public partial class User
            {
                public string Name { get; private set; } = "";
                public static User Create(string name) => new() { Name = name };
            }

            [DtoFor<User>]
            public record UserDto;
            """);

        Assert.Single(run.Reported("MJ008"));
    }

    [Fact]
    public void PolymorphicBase_GeneratesProjectionExpression()
    {
        var dto = DtoHarness.Run(
            """
            using System.Collections.Generic;
            using Majal;

            namespace Test;

            public abstract class Vehicle
            {
                public string Make { get; init; } = "";
            }

            public class Car : Vehicle
            {
                public int Doors { get; init; }
                public static Car Create(string make, int doors) => new() { Make = make, Doors = doors };
            }

            public class Motorcycle : Vehicle
            {
                public bool HasSidecar { get; init; }
                public static Motorcycle Create(string make, bool hasSidecar) => new() { Make = make, HasSidecar = hasSidecar };
            }

            [DtoFor<Vehicle>]
            public abstract partial class VehicleDto;
            """).Clean().Dto("VehicleDto");

        Assert.Contains("Expression<global::System.Func<global::Test.Vehicle, VehicleDto>> Projection", dto);
        Assert.Contains("source is global::Test.Car", dto);
        Assert.Contains("source is global::Test.Motorcycle", dto);
    }

    [Fact]
    public void DtoInclude_GeneratesPropertiesAndForwardMappings()
    {
        var dto = DtoHarness.Run(
            """
            using Majal;

            namespace Test;

            public class Item
            {
                public int Id { get; init; }
                public string Name { get; init; } = "";

                public static Item Create(string name) => new() { Name = name };
            }

            [DtoFor<Item>]
            [DtoInclude(nameof(Item.Id))]
            public partial class ItemDto;
            """).Clean().Dto("ItemDto");

        Assert.Contains("Id { get; init; }", dto);
        Assert.Contains("Id = source.Id,", dto);
    }

    [Fact]
    public void PartialDto_UserDeclaredProperty_AutoMappedInFromAndProjection()
    {
        var dto = DtoHarness.Run(
            """
            using Majal;

            namespace Test;

            public class Person
            {
                public int Id { get; init; }
                public string Name { get; init; } = "";

                public static Person Create(string name) => new() { Name = name };
            }

            [DtoFor<Person>]
            public partial class PersonDto
            {
                public int Id { get; set; }
            }
            """).Clean().Dto("PersonDto");

        Assert.DoesNotContain("public required global::System.Int32 Id { get; init; }", dto);
        Assert.Contains("Id = source.Id,", dto);
    }

    // ---------------------------------------------------------------- incrementality

    [Fact]
    public void UnrelatedEdit_KeepsDtoOutputCached()
    {
        var compilation = DtoHarness.Compile(Orders,
            """
            using Majal;

            [DtoFor<Order>]
            public partial record OrderDto;
            """,
            "public class Unrelated { }");

        var driver = DtoHarness.Driver().RunGenerators(compilation, TestContext.Current.CancellationToken);
        var edited = compilation.ReplaceSyntaxTree(compilation.SyntaxTrees.Last(),
            Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText("public class Unrelated { public int X; }",
                (Microsoft.CodeAnalysis.CSharp.CSharpParseOptions)compilation.SyntaxTrees.First().Options,
                cancellationToken: TestContext.Current.CancellationToken));

        var result = driver.RunGenerators(edited, TestContext.Current.CancellationToken).GetRunResult();
        var dto = result.Results.Single(r => GeneratorExtensions.GetGeneratorType(r.Generator) == typeof(Majal.Generators.Dtos.DtoForGenerator));

        var outputs = dto.TrackedOutputSteps.SelectMany(s => s.Value).SelectMany(s => s.Outputs);
        Assert.All(outputs, o => Assert.True(
            o.Reason is Microsoft.CodeAnalysis.IncrementalStepRunReason.Cached or Microsoft.CodeAnalysis.IncrementalStepRunReason.Unchanged,
            o.Reason.ToString()));
    }

    // ---------------------------------------------------------------- regression suite

    [Fact]
    public void PolymorphicCycle_ReportsMJ103WithoutStackOverflow()
    {
        var run = DtoHarness.Run(
            """
            using System.Collections.Generic;
            using Majal;

            [Entity]
            public abstract partial class MenuItem
            {
                public string Title { get; protected set; } = "";
            }

            [Entity]
            public partial class GroupItem : MenuItem
            {
                public List<MenuItem> Children { get; private set; } = [];
                public static GroupItem Create(string title, List<MenuItem> children) => new() { Title = title, Children = children };
            }

            [DtoFor<MenuItem>]
            public partial record MenuItemDto;
            """);

        Assert.NotEmpty(run.Reported("MJ103"));
    }

    [Fact]
    public void NullablePolymorphicNestedProperty_GeneratesCompilingProjection()
    {
        var run = DtoHarness.Run(Payments,
            """
            using Majal;

            [Entity]
            public partial class Invoice
            {
                public Payment? Payment { get; private set; }
                public static Invoice Create(Payment? payment) => new() { Payment = payment };
            }

            [DtoFor<Invoice>]
            public partial record InvoiceDto;
            """);

        Assert.Empty(run.Errors);
        Assert.Contains("(global::PaymentDto?)(", run.Dto("InvoiceDto"));
    }

    [Fact]
    public void ReadOnlyListOfNestedAndWrapped_MaterializesToListInToEntity()
    {
        var run = DtoHarness.Run(
            """
            using System.Collections.Generic;
            using Majal;

            [ValueObject<string>]
            public partial struct Tag;

            [Entity]
            public partial class Line
            {
                public string Name { get; private set; } = "";
                public static Line Create(string name) => new() { Name = name };
            }

            [Entity]
            public partial class Cart
            {
                public IReadOnlyList<Tag> Tags { get; private set; } = [];
                public IReadOnlyCollection<Line> Lines { get; private set; } = [];
                public static Cart Create(IReadOnlyList<Tag> tags, IReadOnlyCollection<Line> lines) => new() { Tags = tags, Lines = lines };
            }

            [DtoFor<Cart>]
            public partial record CartDto;
            """);

        Assert.Empty(run.Errors);
    }

    [Fact]
    public void MultiLevelPolymorphicHierarchy_OrdersMostDerivedFirst()
    {
        var run = DtoHarness.Run(
            """
            using Majal;

            public abstract class A { public string Name { get; protected set; } = ""; }
            public class B : A
            {
                public static B Create(string name) => new() { Name = name };
            }
            public class C : B
            {
                public int Level { get; private set; }
                public static C Create(string name, int level) => new() { Name = name, Level = level };
            }

            [DtoFor<A>]
            public partial record ADto;
            """);

        Assert.Empty(run.Errors);
        var dto = run.Dto("ADto");
        Assert.True(dto.IndexOf("global::C derived =>", StringComparison.Ordinal) < dto.IndexOf("global::B derived =>", StringComparison.Ordinal));
    }

    [Fact]
    public void AggregateVersionAndTimeline_CanBeIncludedViaDtoInclude()
    {
        var run = DtoHarness.Run(
            """
            using Majal;

            public sealed record Created : IDomainEvent;

            [Entity, Aggregate<Created>, Timeline]
            public partial class Job
            {
                public string Title { get; private set; } = "";
                public static Job Create(string title) => new() { Title = title };
            }

            [DtoFor<Job>]
            [DtoInclude("Version", "Timeline")]
            public partial record JobDto;
            """);

        Assert.Empty(run.Errors);
        var dto = run.Dto("JobDto");
        Assert.Contains("public required uint Version { get; init; }", dto);
        Assert.Contains("TimelineEntry> Timeline { get; init; }", dto);
    }

    [Fact]
    public void NullableFlattenedValueObject_AndCollectionAndMapFromNullables_Compile()
    {
        var run = DtoHarness.Run(
            """
            using System.Collections.Generic;
            using Majal;

            [ValueObject]
            public readonly partial struct Money
            {
                public decimal Amount { get; init; }
                public string Currency { get; init; }
                public static Money Create(decimal amount, string currency) => new() { Amount = amount, Currency = currency };
                private IEnumerable<object?> GetEqualityComponents() { yield return Amount; yield return Currency; }
            }

            [Entity]
            public partial class Buyer
            {
                public string Name { get; private set; } = "";
                public static Buyer Create(string name) => new() { Name = name };
            }

            [Entity]
            public partial class Quote
            {
                public Money? Discount { get; private set; }
                public Buyer? Buyer { get; private set; }
                public List<string?> Labels { get; private set; } = [];
                public static Quote Create(Money? discount, List<string?> labels) => new() { Discount = discount, Labels = labels };
            }

            [DtoFor<Quote>]
            [DtoFlatten<Money>]
            [DtoMember("BuyerName", MapFrom = "Buyer.Name", Nullable = true)]
            public partial record QuoteDto
            {
                public string? BuyerName { get; init; }
            }
            """);

        Assert.Empty(run.Errors);
        var dto = run.Dto("QuoteDto");
        Assert.Contains("IReadOnlyList<string?> Labels", dto);
        Assert.Contains("source.Buyer == null ? null", dto);
    }

    [Fact]
    public void ExpectedVersion_IsFilledFromTheAggregate_AndImplementsIExpectedVersion()
    {
        var run = DtoHarness.Run(
            """
            using Majal;

            [Entity, Aggregate]
            public partial class Pricing
            {
                public string Name { get; private set; } = "";
                public static Pricing Create(string name) => new() { Name = name };
            }

            [Entity]
            public partial class Note
            {
                public string Text { get; private set; } = "";
                public static Note Create(string text) => new() { Text = text };
            }

            [DtoFor<Pricing>(ExpectedVersion = true)]
            public partial record SavePricing;

            [DtoFor<Pricing>]
            public partial record PricingDto;

            [DtoFor<Note>(ExpectedVersion = true)]
            public partial record NoteDto;

            public static class Probe
            {
                public static uint? Read(Pricing pricing) => ((IExpectedVersion)SavePricing.FromEntity(pricing)).ExpectedVersion;
            }
            """).Clean();

        var save = run.Dto("SavePricing");
        Assert.Contains("partial record SavePricing : global::Majal.IExpectedVersion", save);
        Assert.Contains("public uint? ExpectedVersion { get; init; }", save);
        Assert.Contains("ExpectedVersion = source.Version,", save);
        Assert.DoesNotContain("expectedVersion:", save);
        Assert.DoesNotContain("ExpectedVersion", run.Dto("PricingDto"));
        Assert.DoesNotContain("ExpectedVersion", run.Dto("NoteDto"));   // not an aggregate: no version to expect
    }

    [Fact]
    public void RequiredStrings_MarksNonNullableStrings_AcrossNestedDtos_WhenAsked()
    {
        var run = DtoHarness.Run(
            """
            using Majal;

            [assembly: DtoConfig(RequiredStrings = true)]

            [Entity]
            public partial class Line
            {
                public string Product { get; private set; } = "";
                public static Line Create(string product) => new() { Product = product };
            }

            [Entity]
            public partial class Cart
            {
                public string Owner { get; private set; } = "";
                public string? Coupon { get; private set; }
                public int Items { get; private set; }
                public Line First { get; private set; } = null!;
                public static Cart Create(string owner, string? coupon, int items, Line first) =>
                    new() { Owner = owner, Coupon = coupon, Items = items, First = first };
            }

            [DtoFor<Cart>]
            public partial record CartDto;

            [DtoFor<Cart>(RequiredStrings = false)]
            public partial record LooseCartDto;
            """).Clean();

        var cart = run.Dto("CartDto");
        Assert.Contains("[global::System.ComponentModel.DataAnnotations.Required]\n    public required string Owner", cart);
        Assert.DoesNotContain("Required]\n    public string? Coupon", cart);
        Assert.DoesNotContain("Required]\n    public required int Items", cart);
        Assert.Contains("[global::System.ComponentModel.DataAnnotations.Required]", run.Dto("LineDto"));
        Assert.DoesNotContain("DataAnnotations.Required", run.Dto("LooseCartDto"));
    }
}
