using System.Collections.Immutable;
using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Common.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class EntityAttributeRequiredAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "MJ001";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: "This class needs to be marked with Entity attribute as well",
        messageFormat: "Class '{0}' should be marked with [Entity<T>]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeNamedType, SymbolKind.NamedType);
    }

    private static void AnalyzeNamedType(SymbolAnalysisContext context)
    {
        var namedType = (INamedTypeSymbol)context.Symbol;

        // only classes
        if (namedType.TypeKind != TypeKind.Class) return;

        // The same rule the generators apply: entity-only traits generate nothing without [Entity] or [Aggregate].
        var traits = DomainTraitReader.Read(namedType);
        if ((traits & DomainTraits.RequiresEntity) == 0 || (traits & DomainTraits.EntityOrAggregate) != 0) return;

        // report diagnostic on the type identifier
        if (namedType.Locations.FirstOrDefault() is not { IsInSource: true } location) return;
        context.ReportDiagnostic(Diagnostic.Create(Rule, location, namedType.Name));
    }
}