using System.Collections.Immutable;
using Majal.Common.Analyzers;
using Majal.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Tests;

public sealed class StateMachineTransitionAnalyzerTests
{
    [Fact]
    public async Task Reports_InvalidTransitionTarget_MJ011()
    {
        const string source =
            """
            using Majal;

            public enum OtherStatus { Unknown }

            [StateMachine]
            public enum OrderStatus
            {
                [TransitionsTo(OrderStatus.Paid, OtherStatus.Unknown)]
                Draft,
                Paid
            }
            """;

        var diagnostics = await Analyze(source);
        var mj011 = diagnostics.Where(d => d.Id == StateMachineTransitionAnalyzer.InvalidTargetId).ToList();

        Assert.Single(mj011);
        Assert.Equal(DiagnosticSeverity.Error, mj011[0].Severity);
        Assert.Contains("OtherStatus.Unknown", mj011[0].GetMessage());
    }

    [Fact]
    public async Task Reports_TransitionsWithoutStateMachineAttribute_MJ012()
    {
        const string source =
            """
            using Majal;

            public enum OrderStatus
            {
                [TransitionsTo(OrderStatus.Paid)]
                Draft,
                Paid
            }
            """;

        var diagnostics = await Analyze(source);
        var mj012 = diagnostics.Where(d => d.Id == StateMachineTransitionAnalyzer.MissingStateMachineId).ToList();

        Assert.Single(mj012);
        Assert.Equal(DiagnosticSeverity.Warning, mj012[0].Severity);
        Assert.Contains("OrderStatus", mj012[0].GetMessage());
    }

    [Fact]
    public async Task ValidStateMachine_ReportsNoDiagnostics()
    {
        const string source =
            """
            using Majal;

            [StateMachine]
            public enum OrderStatus
            {
                [TransitionsTo(OrderStatus.Paid)]
                Draft,
                Paid
            }
            """;

        var diagnostics = await Analyze(source);
        Assert.Empty(diagnostics);
    }

    private static async Task<ImmutableArray<Diagnostic>> Analyze(string source) =>
        await GeneratorHarness.Compile(source).WithAnalyzers([new StateMachineTransitionAnalyzer()]).GetAnalyzerDiagnosticsAsync();
}
