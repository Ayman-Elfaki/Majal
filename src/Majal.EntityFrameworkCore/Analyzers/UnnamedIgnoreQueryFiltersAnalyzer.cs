using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Majal.EntityFrameworkCore.Analyzers;

/// <summary>
/// Reports <c>IgnoreQueryFilters()</c> without filter names in a project that uses Majal's named filters (MJ010). It
/// lifts every filter, including ones added later, so a query meant to show deleted rows also leaves the data scope.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UnnamedIgnoreQueryFiltersAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "MJ013";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: "Name the query filters to ignore",
        messageFormat:
        "IgnoreQueryFilters() lifts every query filter, the data scope included; name the ones to lift, such as MajalQueryFilters.SoftDeleteOnly, or MajalQueryFilters.All",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var extensions = start.Compilation.GetTypeByMetadataName("Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions");
            if (extensions is null || start.Compilation.GetTypeByMetadataName("Majal.MajalQueryFilters") is null) return;

            start.RegisterOperationAction(operation =>
            {
                var invocation = (IInvocationOperation)operation.Operation;
                var method = invocation.TargetMethod.ReducedFrom ?? invocation.TargetMethod;
                if (method.Name != "IgnoreQueryFilters" || method.Parameters.Length != 1 ||
                    !SymbolEqualityComparer.Default.Equals(method.ContainingType, extensions)) return;

                operation.ReportDiagnostic(Diagnostic.Create(Rule, invocation.Syntax.GetLocation()));
            }, OperationKind.Invocation);
        });
    }
}
