using System.Collections.Immutable;
using Majal.EntityFrameworkCore.Analyzers;
using Majal.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Tests;

public sealed class UnnamedIgnoreQueryFiltersAnalyzerTests
{
    [Fact]
    public async Task Reports_UnnamedIgnoreQueryFilters_MJ013_AndAllowsNamed()
    {
        const string source =
            """
            using System.Collections.Generic;
            using System.Linq;
            using Majal;
            using Microsoft.EntityFrameworkCore;

            namespace Majal
            {
                public static class MajalQueryFilters
                {
                    public const string SoftDeleteOnly = "SoftDelete";
                }
            }

            namespace Microsoft.EntityFrameworkCore
            {
                public static class EntityFrameworkQueryableExtensions
                {
                    public static IQueryable<TEntity> IgnoreQueryFilters<TEntity>(this IQueryable<TEntity> source)
                        where TEntity : class => source;

                    public static IQueryable<TEntity> IgnoreQueryFilters<TEntity>(this IQueryable<TEntity> source, IReadOnlyCollection<string> filterNames)
                        where TEntity : class => source;
                }
            }

            public class Sample
            {
                public IQueryable<object> Bad(IQueryable<object> query) => query.IgnoreQueryFilters();
                public IQueryable<object> Good(IQueryable<object> query) => query.IgnoreQueryFilters([MajalQueryFilters.SoftDeleteOnly]);
            }
            """;

        var diagnostics = await Analyze(source);
        var mj013 = diagnostics.Where(d => d.Id == UnnamedIgnoreQueryFiltersAnalyzer.DiagnosticId).ToList();

        Assert.Single(mj013);
        Assert.Equal(DiagnosticSeverity.Warning, mj013[0].Severity);
    }

    private static async Task<ImmutableArray<Diagnostic>> Analyze(string source) =>
        await GeneratorHarness.Compile(source).WithAnalyzers([new UnnamedIgnoreQueryFiltersAnalyzer()]).GetAnalyzerDiagnosticsAsync();
}
