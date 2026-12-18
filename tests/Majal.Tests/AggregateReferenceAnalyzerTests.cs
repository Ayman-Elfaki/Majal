using System.Collections.Immutable;
using Majal.Common.Analyzers;
using Majal.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Tests;

public sealed class AggregateReferenceAnalyzerTests
{
    private const string Source =
        """
        using System;
        using System.Collections.Generic;
        using Majal;

        [Aggregate]
        public partial class Customer
        {
            public List<Order> Orders { get; private set; } = [];      // MJ021: another root
        }

        [Aggregate]
        public partial class Order
        {
            private readonly List<OrderLine> _lines = [];
            public IReadOnlyList<OrderLine> Lines => _lines;          // fine: its own child
            public Customer Customer { get; private set; } = null!;   // MJ021
            [References<Customer>] public Guid CustomerId { get; private set; } // fine: by id
            public Order? Previous { get; private set; }              // fine: same type
        }

        [Entity]
        public partial class OrderLine
        {
            public Order Order { get; private set; } = null!;         // fine: back to the root that holds it
            public Product Product { get; private set; } = null!;     // MJ021
            public Product[] Alternatives { get; private set; } = []; // MJ021
        }

        [Aggregate]
        public partial class Product
        {
            public string Name { get; private set; } = "";            // fine: not an entity
        }

        public sealed partial class Bundle : Product                  // an aggregate through its base type
        {
            public Product Main { get; private set; } = null!;        // fine: same hierarchy
        }

        public class ReadModel
        {
            public Order Order { get; set; } = null!;                 // fine: not an entity
        }
        """;

    [Fact]
    public async Task Reports_NavigationsToOtherAggregateRoots()
    {
        var messages = (await Analyze(Source))
            .Where(d => d.Id == AggregateReferenceAnalyzer.DiagnosticId)
            .Select(d => d.GetMessage())
            .OrderBy(m => m, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(
        [
            "'Customer.Orders' holds the 'Order' aggregate; reference it by id instead ([References<Order>] on a 'Order' id property)",
            "'Order.Customer' holds the 'Customer' aggregate; reference it by id instead ([References<Customer>] on a 'Customer' id property)",
            "'OrderLine.Alternatives' holds the 'Product' aggregate; reference it by id instead ([References<Product>] on a 'Product' id property)",
            "'OrderLine.Product' holds the 'Product' aggregate; reference it by id instead ([References<Product>] on a 'Product' id property)",
        ], messages);
    }

    [Fact]
    public async Task Diagnostics_AreSuggestions_ByDefault()
    {
        var diagnostics = await Analyze(Source);

        Assert.NotEmpty(diagnostics);
        Assert.All(diagnostics, d => Assert.Equal(DiagnosticSeverity.Info, d.Severity));
    }

    private static async Task<ImmutableArray<Diagnostic>> Analyze(string source) =>
        await GeneratorHarness.Compile(source).WithAnalyzers([new AggregateReferenceAnalyzer()]).GetAnalyzerDiagnosticsAsync();
}
