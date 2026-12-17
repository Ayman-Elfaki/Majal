using System.Collections.Immutable;
using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Common.Analyzers;

/// <summary>
/// Keeps entities and aggregates in charge of their own state: a property has no public setter (MJ017), because state
/// changes through behaviour methods that keep the invariants, and no constructor is public (MJ018), because entities
/// are created through static factories that validate their input. Both are suggestions by default; raise them in
/// <c>.editorconfig</c> (<c>dotnet_diagnostic.MJ017.severity = warning</c>).
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class EntityEncapsulationAnalyzer : DiagnosticAnalyzer
{
    public const string PublicSetterId = "MJ017";
    public const string PublicConstructorId = "MJ018";

    private static readonly DiagnosticDescriptor PublicSetter = new(
        id: PublicSetterId,
        title: "Entities change through their own methods",
        messageFormat: "'{0}.{1}' has a public {2} accessor; change it through a method of '{0}' that keeps its rules",
        category: "Design",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor PublicConstructor = new(
        id: PublicConstructorId,
        title: "Entities are created through factories",
        messageFormat: "'{0}' has a public constructor; create it through a static factory that validates its input",
        category: "Design",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(PublicSetter, PublicConstructor);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeAccessor, SyntaxKind.SetAccessorDeclaration, SyntaxKind.InitAccessorDeclaration);
        context.RegisterSyntaxNodeAction(AnalyzeConstructor, SyntaxKind.ConstructorDeclaration);
        context.RegisterSyntaxNodeAction(AnalyzePrimaryConstructor, SyntaxKind.ClassDeclaration);
    }

    private static void AnalyzeAccessor(SyntaxNodeAnalysisContext context)
    {
        var accessor = (AccessorDeclarationSyntax)context.Node;
        if (context.SemanticModel.GetDeclaredSymbol(accessor, context.CancellationToken) is not IMethodSymbol
            {
                DeclaredAccessibility: Accessibility.Public, IsStatic: false,
                AssociatedSymbol: IPropertySymbol { ExplicitInterfaceImplementations.Length: 0 } property
            })
            return;

        if (!IsEntity(property.ContainingType) || ImplementsInterfaceSetter(property)) return;

        context.ReportDiagnostic(Diagnostic.Create(PublicSetter, accessor.GetLocation(),
            property.ContainingType.Name, property.Name, accessor.Keyword.ValueText));
    }

    private static void AnalyzeConstructor(SyntaxNodeAnalysisContext context)
    {
        var constructor = (ConstructorDeclarationSyntax)context.Node;
        if (context.SemanticModel.GetDeclaredSymbol(constructor, context.CancellationToken) is not
            { DeclaredAccessibility: Accessibility.Public, IsStatic: false, ContainingType: { IsAbstract: false } type })
            return;

        if (IsEntity(type))
            context.ReportDiagnostic(Diagnostic.Create(PublicConstructor, constructor.Identifier.GetLocation(), type.Name));
    }

    private static void AnalyzePrimaryConstructor(SyntaxNodeAnalysisContext context)
    {
        var declaration = (ClassDeclarationSyntax)context.Node;
        if (declaration.ParameterList is null) return;
        if (context.SemanticModel.GetDeclaredSymbol(declaration, context.CancellationToken) is not
            { IsAbstract: false, DeclaredAccessibility: Accessibility.Public } type)
            return;

        if (IsEntity(type))
            context.ReportDiagnostic(Diagnostic.Create(PublicConstructor, declaration.ParameterList.GetLocation(), type.Name));
    }

    private static bool IsEntity(INamedTypeSymbol type) =>
        DomainTraitReader.FindInHierarchy(type, DomainTraits.Entity | DomainTraits.Aggregate) is not null;

    // A setter an interface requires has to stay public.
    private static bool ImplementsInterfaceSetter(IPropertySymbol property)
    {
        foreach (var contract in property.ContainingType.AllInterfaces)
        foreach (var member in contract.GetMembers(property.Name).OfType<IPropertySymbol>())
        {
            if (member.SetMethod is not null &&
                SymbolEqualityComparer.Default.Equals(property.ContainingType.FindImplementationForInterfaceMember(member), property))
                return true;
        }

        return false;
    }
}
