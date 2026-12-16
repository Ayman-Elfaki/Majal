using System.Collections.Immutable;
using Majal.Generators.StateMachines;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Common.Analyzers;

/// <summary>
/// Reports <see cref="TransitionsToAttribute"/> arguments that are not members of the enum they decorate (MJ008), and
/// transitions on an enum without <see cref="StateMachineAttribute"/>, which generate nothing (MJ009).
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class StateMachineTransitionAnalyzer : DiagnosticAnalyzer
{
    public const string InvalidTargetId = "MJ008";
    public const string MissingStateMachineId = "MJ009";

    private static readonly DiagnosticDescriptor InvalidTarget = new(
        id: InvalidTargetId,
        title: "A transition target must be a member of the same enum",
        messageFormat: "'{0}' is not a member of '{1}', so '{2}' cannot transition to it",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor MissingStateMachine = new(
        id: MissingStateMachineId,
        title: "Transitions need a [StateMachine] enum",
        messageFormat: "'{0}' has [TransitionsTo] members but no [StateMachine] attribute, so no transitions are generated",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(InvalidTarget, MissingStateMachine);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(Analyze, SymbolKind.NamedType);
    }

    private static void Analyze(SymbolAnalysisContext context)
    {
        if (context.Symbol is not INamedTypeSymbol { TypeKind: TypeKind.Enum } enumType) return;

        var isStateMachine = enumType.GetAttributes().Any(a => IsMajal(a, StateMachineGenerator.AttributeName));
        var reportedMissing = false;

        foreach (var member in enumType.GetMembers().OfType<IFieldSymbol>())
        foreach (var attribute in member.GetAttributes())
        {
            if (!IsMajal(attribute, StateMachineGenerator.TransitionsAttributeName)) continue;

            var location = attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation()
                           ?? member.Locations.FirstOrDefault();

            if (!isStateMachine && !reportedMissing)
            {
                context.ReportDiagnostic(Diagnostic.Create(MissingStateMachine, enumType.Locations.FirstOrDefault(), enumType.Name));
                reportedMissing = true;
            }

            foreach (var argument in attribute.ConstructorArguments)
            foreach (var state in argument.Kind == TypedConstantKind.Array ? argument.Values : ImmutableArray.Create(argument))
            {
                if (StateMachineGenerator.MemberName(enumType, state) is not null) continue;

                context.ReportDiagnostic(Diagnostic.Create(InvalidTarget, location,
                    Display(state), enumType.Name, member.Name));
            }
        }
    }

    private static string Display(TypedConstant state)
    {
        if (state.IsNull) return "null";
        if (state.Type is INamedTypeSymbol { TypeKind: TypeKind.Enum } type &&
            type.GetMembers().OfType<IFieldSymbol>().FirstOrDefault(f => f.HasConstantValue && Equals(f.ConstantValue, state.Value)) is { } field)
            return $"{type.Name}.{field.Name}";

        return state.Value?.ToString() ?? "?";
    }

    private static bool IsMajal(AttributeData attribute, string name) =>
        attribute.AttributeClass is { } type && type.Name == name &&
        type.ContainingNamespace.ToDisplayString() == StateMachineGenerator.AttributeNamespace;
}
