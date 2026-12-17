using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;

namespace Majal.Common.Diagnostics;

/// <summary>Diagnostics the generators report when they can't generate code for a target.</summary>
public static class MajalDiagnostics
{
    public static readonly DiagnosticDescriptor TypeMustBePartial = new(
        id: "MJ008",
        title: "The type must be partial",
        messageFormat: "'{0}' must be declared partial for Majal to generate [{1}] code into it",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Majal adds members through another partial declaration, so the target and every type it is nested in must be partial.");

    public static readonly DiagnosticDescriptor RecordNotSupported = new(
        id: "MJ009",
        title: "Records are not supported here",
        messageFormat: "[{1}] can't be applied to record '{0}': records already define the equality Majal generates; use a class or struct",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor GenericSingleValueObject = new(
        id: "MJ010",
        title: "Single-value value objects can't be generic",
        messageFormat: "[ValueObject<T>] can't be applied to '{0}' because it is generic or nested in a generic type; its JSON and type converters are attached with typeof(), which can't name an open generic type",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor StateMachineNotAccessible = new(
        id: "MJ019",
        title: "State machine enum is not accessible from top-level transitions class",
        messageFormat: "[StateMachine] can't generate extension methods for '{0}' because it is private/protected, file-local, or nested in a generic type",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor EncapsulatedShape = new(
        id: "MJ020",
        title: "[Encapsulated] needs a partial, get-only collection property",
        messageFormat: "[Encapsulated] can't be applied to '{0}': declare it as an instance 'partial' property with only 'get;', of type IReadOnlyList<T>, IReadOnlyCollection<T>, IEnumerable<T> or IReadOnlySet<T>",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Majal implements the property over a generated private list, so it must be a partial property declaration without a body, initializer or setter.");
}

/// <summary>Checks every feature applies to its target before extracting anything.</summary>
public static class Targets
{
    /// <summary>
    /// The attributed type, or a diagnostic when Majal can't generate into it: a record where records aren't
    /// supported, or a non-partial declaration (of the type or a type it is nested in).
    /// </summary>
    public static (INamedTypeSymbol? Symbol, DiagnosticInfo? Problem) Check(
        GeneratorAttributeSyntaxContext context, string attributeName, bool allowRecords, CancellationToken ct)
    {
        if (context.TargetSymbol is not INamedTypeSymbol symbol) return (null, null);

        if (symbol.IsRecord && !allowRecords)
            return (null, DiagnosticInfo.Create(MajalDiagnostics.RecordNotSupported, symbol, symbol.Name, attributeName));

        if (PartialDeclarations.FindNonPartial(symbol, ct) is { } nonPartial)
            return (null, DiagnosticInfo.Create(MajalDiagnostics.TypeMustBePartial, nonPartial, nonPartial.Name, attributeName));

        return (symbol, null);
    }

    /// <summary><see cref="Check"/> for traits that require <c>[Entity]</c> on the same type.</summary>
    public static Extracted<TypeShape> CheckEntityTrait(
        GeneratorAttributeSyntaxContext context, string attributeName, CancellationToken ct)
    {
        // Problems with the declaration are reported once, by the entity generator, not again for every trait.
        var (symbol, _) = Check(context, attributeName, allowRecords: false, ct);
        if (symbol is null) return Extracted<TypeShape>.Skip;

        // Without [Entity] or [Aggregate] the analyzer reports MJ001; there is nothing to generate into.
        if ((DomainTraitReader.Read(symbol) & DomainTraits.EntityOrAggregate) == 0) return Extracted<TypeShape>.Skip;

        return TypeShape.From(symbol);
    }
}
