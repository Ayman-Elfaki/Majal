using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.EntityFrameworkCore.Analyzers;

/// <summary>
/// Reports domain events that no <c>IDomainEventReaction&lt;TEvent&gt;</c> in the project handles (MJ011). Reactions run
/// by the event's exact type, so a reaction to a base event type doesn't count. It is informational: events can also be
/// published after the commit instead.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UnhandledDomainEventAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "MJ014";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: "Domain event has no reaction",
        messageFormat:
        "No IDomainEventReaction<{0}> is declared in this project; reactions run by the event's exact type",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var compilation = start.Compilation;
            var domainEvent = compilation.GetTypeByMetadataName("Majal.IDomainEvent");
            var aggregate = compilation.GetTypeByMetadataName("Majal.IAggregate`1");
            var reaction = compilation.GetTypeByMetadataName("Majal.IDomainEventReaction`1");
            var contextReaction = compilation.GetTypeByMetadataName("Majal.IDomainEventReaction`2");
            if (aggregate is null || reaction is null) return;

            var eventBases = new ConcurrentDictionary<ITypeSymbol, byte>(SymbolEqualityComparer.Default);
            var candidates = new ConcurrentBag<INamedTypeSymbol>();
            var handled = new ConcurrentDictionary<ITypeSymbol, byte>(SymbolEqualityComparer.Default);

            start.RegisterSymbolAction(symbolContext =>
            {
                var type = (INamedTypeSymbol)symbolContext.Symbol;
                foreach (var contract in type.AllInterfaces)
                {
                    if (SymbolEqualityComparer.Default.Equals(contract.OriginalDefinition, aggregate))
                        eventBases.TryAdd(contract.TypeArguments[0], 0);
                    else if (SymbolEqualityComparer.Default.Equals(contract.OriginalDefinition, reaction) ||
                             SymbolEqualityComparer.Default.Equals(contract.OriginalDefinition, contextReaction))
                        handled.TryAdd(contract.TypeArguments[0], 0);
                }

                if (type.TypeKind is TypeKind.Class or TypeKind.Struct && !type.IsAbstract && !type.IsStatic && !type.IsGenericType)
                    candidates.Add(type);
            }, SymbolKind.NamedType);

            start.RegisterCompilationEndAction(end =>
            {
                if (domainEvent is not null) eventBases.TryAdd(domainEvent, 0);

                foreach (var type in candidates)
                {
                    if (handled.ContainsKey(type) || !IsEvent(type, eventBases)) continue;

                    end.ReportDiagnostic(Diagnostic.Create(Rule, type.Locations.FirstOrDefault(), type.Name));
                }
            });
        });
    }

    private static bool IsEvent(INamedTypeSymbol type, ConcurrentDictionary<ITypeSymbol, byte> eventBases)
    {
        if (eventBases.ContainsKey(type)) return true;

        for (var current = type.BaseType; current is not null; current = current.BaseType)
            if (eventBases.ContainsKey(current)) return true;

        return type.AllInterfaces.Any(eventBases.ContainsKey);
    }
}
