using Majal.Tests.Infrastructure;

namespace Majal.Tests.Snapshots;

/// <summary>
/// The generated code for one representative declaration per feature, as reviewable <c>.verified.cs</c> files. A change
/// to a template shows up as a diff of these files.
/// </summary>
public sealed class GeneratedCodeSnapshotTests
{
    [Fact]
    public void Entity() => Verify("""
        using Majal;
        namespace Shop;

        [Entity]
        public partial class Customer
        {
            public Address? Address { get; set; }
        }

        [Entity<int>]
        public sealed partial class Address;
        """);

    [Fact]
    public void Encapsulated() => Verify("""
        using System.Collections.Generic;
        using Majal;
        namespace Shop;

        public sealed record Tier(int From, decimal Price);

        [Entity]
        public sealed partial class PriceList
        {
            [Encapsulated] public partial IReadOnlyList<Tier> Tiers { get; }

            [Encapsulated] public partial IReadOnlySet<string?> Tags { get; }
        }
        """);

    [Fact]
    public void DerivedEntity() => Verify("""
        using Majal;
        namespace Shop;

        [Entity]
        public partial class Payment;

        [Entity]
        public partial class Customer;

        public partial class CardPayment : Payment
        {
            public Customer Owner { get; set; } = null!;
        }
        """);

    [Fact]
    public void Aggregate() => Verify("""
        using Majal;
        namespace Shop;

        public abstract record OrderEvent : IDomainEvent;

        [Entity, Aggregate<OrderEvent>]
        public partial class Order;
        """);

    [Fact]
    public void Traits() => Verify("""
        using Majal;
        namespace Shop;

        [Entity, Auditable, SoftDeletable, Sortable, Translatable]
        public partial class Product;
        """);

    [Fact]
    public void ValueObjects() => Verify("""
        using Majal;
        namespace Shop;

        public enum Tier { Bronze, Silver }

        [ValueObject<string>]
        public partial struct Email;

        [ValueObject<Tier>]
        public partial struct CustomerTier;

        [ValueObject]
        public partial class Money
        {
            public decimal Amount { get; private init; }
            public string Currency { get; private init; } = "";
            private System.Collections.Generic.IEnumerable<object?> GetEqualityComponents()
            {
                yield return Amount;
                yield return Currency;
            }
        }
        """);

    [Fact]
    public void ScopeKey() => Verify("""
        using Majal;
        namespace Shop;

        [Entity]
        public partial class Ticket
        {
            [ScopeKey] public System.Guid TenantId { get; private set; }
        }
        """);


    [Fact]
    public void ValueObjectVariants() => Verify("""
        using Majal;
        namespace Shop;

        [System.Flags]
        public enum Permission { None = 0, Read = 1, Write = 2 }

        [ValueObject<int>]
        public partial struct Quantity;

        [ValueObject<Permission>]
        public partial struct Permissions;

        [ValueObject<string>]
        public partial struct Sku
        {
            public const int MaxLength = 32;
            public static Sku Create(string value) => new() { Value = value.ToUpperInvariant() };
            public override string ToString() => Value;
        }

        [ValueObject]
        public partial struct Range
        {
            public int From { get; init; }
            public int To { get; init; }
            public System.Collections.Generic.List<int> Steps { get; init; }
            private System.Collections.Generic.IEnumerable<object?> GetEqualityComponents()
            {
                yield return From;
                yield return To;
                yield return Steps;
            }
        }
        """);

    [Fact]
    public void TranslatableOptions() => Verify("""
        using Majal;
        [assembly: TranslatableOptions("en", "ar", "fr")]
        namespace Shop;

        [Entity, Translatable]
        public partial class Page;
        """);

    [Fact]
    public void TranslatableOptionsWithCustomException() => Verify("""
        using Majal;
        [assembly: TranslatableOptions(typeof(Shop.LocaleException), "en", "ar", Namespace = "Shop.Localization")]
        namespace Shop;

        public sealed class LocaleException(string message) : System.Exception(message);
        """);

    [Fact]
    public void EfCore() => Verify("""
        using Majal;
        [assembly: SortableOptions(BatchThreshold = 50, BatchSize = 10)]
        namespace Shop;

        [Entity, Sortable]
        public partial class Line;

        [ValueObject<string>]
        public partial struct Code { public const int MaxLength = 8; }

        [ValueObject<int>]
        public partial struct Count;
        """, efCore: true);

    [Fact]
    public void Dtos() => Verify("""
        using Majal;
        namespace Shop;

        [ValueObject<string>]
        public partial struct Email;

        [Entity]
        public partial class Customer
        {
            public string Name { get; private set; } = "";
            public Email Email { get; private set; }
            public static Customer Create(string name, Email email) => new() { Name = name, Email = email };
        }

        [DtoFor<Customer>]
        public partial record CustomerDto;

        public static partial class Api
        {
            [DtoFor<Customer>(Directions = MapDirection.ToDto)]
            public partial record CustomerSummary;
        }
        """, dtos: true);

    [Fact]
    public void StateMachineAndTimeline() => Verify("""
        using Majal;
        namespace Shop;

        [StateMachine]
        public enum OrderStatus
        {
            [TransitionsTo(OrderStatus.Paid)]
            Placed,
            Paid
        }

        [Entity, Timeline]
        public partial class Order
        {
            public OrderStatus Status { get; private set; } = OrderStatus.Placed;
        }
        """);

    private static void Verify(string source, bool efCore = false, bool dtos = false,
        [System.Runtime.CompilerServices.CallerMemberName] string test = "")
    {
        var generators = GeneratorHarness.CoreGenerators().ToList();
        if (efCore)
        {
            generators.Add(new Majal.Generators.Sortables.SortableEfCoreGenerator());
            generators.Add(new Majal.Generators.ValueObjects.ValueObjectEfCoreGenerator());
        }

        if (dtos) generators.Add(new Majal.Generators.Dtos.DtoForGenerator());

        var result = GeneratorHarness.Run([source], [.. generators]);

        // EF Core output needs EF Core to compile; it is compiled for real in Majal.EntityFrameworkCore.Tests.
        IReadOnlyList<Microsoft.CodeAnalysis.Diagnostic> errors = efCore
            ? []
            : result.CompilationErrors;
        Assert.True(errors.Count == 0 && result.GeneratorDiagnostics.IsEmpty, result.Describe());
        Snapshot.Match(result, test);
    }
}
