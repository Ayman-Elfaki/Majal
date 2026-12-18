using System.Collections.Immutable;
using Majal.Common.Analyzers;
using Majal.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Tests;

public sealed class DerivedEntityPartialRequiredAnalyzerTests
{
    [Fact]
    public async Task Reports_NonPartialDerivedEntityWithNavigation_MJ007()
    {
        const string source =
            """
            using Majal;

            [Entity]
            public partial class Customer { }

            [Entity]
            public partial class Order { }

            public class SpecialOrder : Order
            {
                public Customer Customer { get; set; } = null!;
            }
            """;

        var diagnostics = await Analyze(source);
        var mj007 = diagnostics.Where(d => d.Id == DerivedEntityPartialRequiredAnalyzer.DiagnosticId).ToList();

        Assert.Single(mj007);
        Assert.Equal(DiagnosticSeverity.Warning, mj007[0].Severity);
        Assert.Contains("SpecialOrder", mj007[0].GetMessage());
    }

    [Fact]
    public async Task PartialDerivedEntity_OrExplicitForeignKey_ReportsNoDiagnostics()
    {
        const string source =
            """
            using System;
            using Majal;

            [Entity]
            public partial class Customer { }

            [Entity]
            public partial class Order { }

            public partial class PartialSpecialOrder : Order
            {
                public Customer Customer { get; set; } = null!;
            }

            public class ExplicitFkOrder : Order
            {
                public Guid CustomerId { get; set; }
                public Customer Customer { get; set; } = null!;
            }
            """;

        var diagnostics = await Analyze(source);
        Assert.Empty(diagnostics);
    }

    private static async Task<ImmutableArray<Diagnostic>> Analyze(string source) =>
        await GeneratorHarness.Compile(source).WithAnalyzers([new DerivedEntityPartialRequiredAnalyzer()]).GetAnalyzerDiagnosticsAsync();
}
