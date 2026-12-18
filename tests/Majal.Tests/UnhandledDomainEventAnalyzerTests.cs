using System.Collections.Immutable;
using Majal.EntityFrameworkCore.Analyzers;
using Majal.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Tests;

public sealed class UnhandledDomainEventAnalyzerTests
{
    [Fact]
    public async Task Reports_UnhandledDomainEvent_MJ014_AndIgnoresHandled()
    {
        const string source =
            """
            using System.Threading;
            using System.Threading.Tasks;
            using Majal;

            public sealed record OrderCreated : IDomainEvent;
            public sealed record OrderCancelled : IDomainEvent;

            public sealed class OrderCreatedReaction : IDomainEventReaction<OrderCreated>
            {
                public Task ReactAsync(OrderCreated domainEvent, CancellationToken cancellationToken = default)
                    => Task.CompletedTask;
            }
            """;

        var diagnostics = await Analyze(source);
        var mj014 = diagnostics.Where(d => d.Id == UnhandledDomainEventAnalyzer.DiagnosticId).ToList();

        Assert.Single(mj014);
        Assert.Equal(DiagnosticSeverity.Info, mj014[0].Severity);
        Assert.Contains("OrderCancelled", mj014[0].GetMessage());
    }

    private static async Task<ImmutableArray<Diagnostic>> Analyze(string source) =>
        await GeneratorHarness.Compile(source).WithAnalyzers([new UnhandledDomainEventAnalyzer()]).GetAnalyzerDiagnosticsAsync();
}
