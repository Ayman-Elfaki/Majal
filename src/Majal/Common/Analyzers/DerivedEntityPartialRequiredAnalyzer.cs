using System.Collections.Immutable;
using Majal.Common.Abstractions;
using Majal.Generators.Entities;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Common.Analyzers;

/// <summary>
/// Reports derived entity classes that declare navigation properties but are not <c>partial</c>,
/// which prevents the generator from emitting their foreign key properties.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DerivedEntityPartialRequiredAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "MJ007";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: "Derived entity class must be partial to generate foreign keys",
        messageFormat:
        "Class '{0}' derives from an entity and has navigation properties, so it should be declared 'partial' for foreign keys to be generated",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Warning,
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

        if (namedType.TypeKind != TypeKind.Class) return;

        // types with their own entity or aggregate attribute are covered by the entity generator
        if ((DomainTraitReader.Read(namedType) & DomainTraits.EntityOrAggregate) != 0) return;

        // must derive from an entity
        if (!IsEntityType(namedType.BaseType)) return;

        // check partial on both this type and containing types
        if (PartialDeclarations.FindNonPartial(namedType, context.CancellationToken) is not { } nonPartial) return;

        if (!namedType.GetMembers().OfType<IPropertySymbol>().Any(p => IsNavigationProperty(p, namedType))) return;

        if (nonPartial.Locations.FirstOrDefault() is not { IsInSource: true } location) return;
        context.ReportDiagnostic(Diagnostic.Create(Rule, location, nonPartial.Name));
    }

    private static bool IsNavigationProperty(IPropertySymbol property, INamedTypeSymbol owner)
    {
        if (property.IsStatic || property.IsIndexer) return false;
        if (property.DeclaredAccessibility != Accessibility.Public) return false;
        if (property.GetMethod is null || property.SetMethod is null) return false;
        if (property.GetAttributes().Any(a => a.AttributeClass?.Name is "NotMappedAttribute" or "NotMapped"))
            return false;
        if (property.Type.GetCollectionInfo().IsCollection) return false;
        if (HasMemberInHierarchy(owner, $"{property.Name}Id")) return false;

        var (unwrapped, _) = property.Type.UnwrapNullable();
        if (unwrapped is not INamedTypeSymbol target) return false;

        return IsEntityType(target) || target.HasAnyMajaAttribute("AggregateAttribute") ||
               ImplementsMajalContract(target, "IAggregate", "IAggregate`1");
    }

    private static bool IsEntityType(INamedTypeSymbol? type) =>
        type is not null &&
        (DomainTraitReader.FindInHierarchy(type, DomainTraits.EntityOrAggregate) is not null ||
         ImplementsMajalContract(type, "IEntity", "IEntity`1"));

    private static bool ImplementsMajalContract(INamedTypeSymbol type, string name, string genericName) =>
        type.AllInterfaces.Any(i =>
            (i.MetadataName == name || i.MetadataName == genericName) &&
            i.ContainingNamespace is { Name: KnownAttributes.Namespace, ContainingNamespace.IsGlobalNamespace: true });

    private static bool HasMemberInHierarchy(INamedTypeSymbol type, string memberName)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (!current.GetMembers(memberName).IsEmpty) return true;
        }

        return false;
    }
}
