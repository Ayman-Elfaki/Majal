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

    private static void Verify(string source, [System.Runtime.CompilerServices.CallerMemberName] string test = "")
    {
        var result = GeneratorHarness.Run(source);
        Assert.True(result.CompilationErrors.Count == 0 && result.GeneratorDiagnostics.IsEmpty, result.Describe());
        Snapshot.Match(result, test);
    }
}
