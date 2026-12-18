using System.Collections.Immutable;
using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Common.Analyzers;

/// <summary>
/// Keeps aggregates apart (MJ021): an entity or aggregate that holds another aggregate root, or a collection of them,
/// through a navigation can load, change and save it in the same transaction, so the two stop being separate
/// consistency boundaries. Reference the other root by its id instead, marked <c>[References&lt;T&gt;]</c>.
/// </summary>
/// <remarks>
/// A navigation is allowed to the entity's own type (a tree such as a parent category), and from a child entity back to
/// the root that holds it (the root has a navigation to the child's type). Two roots that hold each other are both
/// reported. It is a suggestion by default; raise it in
/// <c>.editorconfig</c> (<c>dotnet_diagnostic.MJ021.severity = warning</c>).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AggregateReferenceAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "MJ021";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: "Aggregates reference other aggregates by id",
        messageFormat: "'{0}.{1}' holds the '{2}' aggregate; reference it by id instead ([References<{2}>] on a '{2}' id property)",
        category: "Design",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeProperty, SymbolKind.Property);
    }

    private static void AnalyzeProperty(SymbolAnalysisContext context)
    {
        var property = (IPropertySymbol)context.Symbol;
        if (property.IsStatic || property.IsImplicitlyDeclared || property.IsIndexer) return;

        var owner = property.ContainingType;
        if (DomainTraitReader.FindInHierarchy(owner, DomainTraits.EntityOrAggregate) is null) return;

        if (Navigated(property.Type) is not { } target) return;
        if (DomainTraitReader.FindInHierarchy(target, DomainTraits.Aggregate) is null) return;

        // A tree of the same type, or a child pointing back at the root that holds it, stays inside one aggregate.
        if (IsSameOrDerived(owner, target) || IsSameOrDerived(target, owner)) return;
        if (DomainTraitReader.FindInHierarchy(owner, DomainTraits.Aggregate) is null && Holds(target, owner)) return;

        var location = property.Locations.FirstOrDefault(l => l.IsInSource);
        if (location is null) return;

        context.ReportDiagnostic(Diagnostic.Create(Rule, location, owner.Name, property.Name, target.Name));
    }

    /// <summary>The entity type a property navigates to: the type itself, or the element type of a collection.</summary>
    private static INamedTypeSymbol? Navigated(ITypeSymbol type)
    {
        if (type is IArrayTypeSymbol array) return array.ElementType as INamedTypeSymbol;
        if (type is not INamedTypeSymbol named) return null;
        if (named.SpecialType == SpecialType.System_String) return null;

        foreach (var candidate in named.AllInterfaces.Add(named))
        {
            if (candidate is { Name: "IEnumerable", Arity: 1, ContainingNamespace: { Name: "Generic" } } &&
                candidate.TypeArguments[0] is INamedTypeSymbol element)
                return element;
        }

        return named.TypeKind == TypeKind.Class ? named : null;
    }

    private static bool IsSameOrDerived(INamedTypeSymbol type, INamedTypeSymbol ancestor)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, ancestor.OriginalDefinition))
                return true;
        }

        return false;
    }

    /// <summary>Whether <paramref name="root"/> (or a base type) has a navigation to <paramref name="child"/>'s type.</summary>
    private static bool Holds(INamedTypeSymbol root, INamedTypeSymbol child)
    {
        for (var current = root; current is not null; current = current.BaseType)
        {
            foreach (var member in current.GetMembers())
            {
                if (member is IPropertySymbol { IsStatic: false } p && Navigated(p.Type) is { } held &&
                    (IsSameOrDerived(child, held) || IsSameOrDerived(held, child)))
                    return true;
                if (member is IFieldSymbol { IsStatic: false, IsImplicitlyDeclared: false } f && Navigated(f.Type) is { } heldField &&
                    (IsSameOrDerived(child, heldField) || IsSameOrDerived(heldField, child)))
                    return true;
            }
        }

        return false;
    }
}
