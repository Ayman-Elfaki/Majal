using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majal.Common.Abstractions;

/// <summary>A state of an aggregate. <paramref name="Properties"/> are those it declares itself.</summary>
public sealed record StateModel(string TypeName, string FullName, string StoredName, EquatableList<MemberFacts> Properties, EquatableList<string> Invariants);

/// <summary>A column of the row: a property of the aggregate, or of some of its states.</summary>
/// <param name="IsShared">Whether every state has it, so it is read from the aggregate itself.</param>
public sealed record ColumnModel(string Name, TypeFacts Type, bool IsShared, bool IsNullable);

/// <summary>An aggregate as every generator sees it.</summary>
public sealed record AggregateModel(
    TypeShape Shape, string Accessibility, string Name, TypeFacts Id, bool HasStates,
    EquatableList<MemberFacts> Properties, EquatableList<string> Invariants, EquatableList<StateModel> States)
{
    public const string SingleState = "active";

    public string RowName => Shape.Name + "Row";

    public string FullRowName => FullRowNameOf(Shape);

    public static string FullRowNameOf(TypeShape shape) => $"global::{(shape.Namespace is null ? "" : shape.Namespace + ".")}{shape.Name}Row";

    /// <summary>Everything a state has, the aggregate's properties first.</summary>
    public IEnumerable<MemberFacts> PropertiesOf(StateModel state) => HasStates ? Properties.Concat(state.Properties) : Properties;

    /// <summary>The columns besides the id, state and version.</summary>
    public IEnumerable<ColumnModel> Columns()
    {
        foreach (var property in Properties.Where(p => p.Name != "Id"))
            yield return new ColumnModel(property.Name, property.Type, true, property.Type.IsNullable);
        if (!HasStates) yield break;
        foreach (var column in States.SelectMany(s => s.Properties).GroupBy(p => p.Name))
        {
            yield return new ColumnModel(column.Key, column.First().Type with { IsNullable = false }, false,
                column.Count() < States.Count || column.Any(p => p.Type.IsNullable));
        }
    }

    public static AggregateModel? Extract(INamedTypeSymbol symbol, Diagnostics diagnostics, CancellationToken ct)
    {
        var nested = symbol.GetTypeMembers().Where(t => t.HasMajalAttribute("StateAttribute")).ToList();
        if (!symbol.IsRecord || symbol.IsValueType || symbol.IsGenericType || symbol.ContainingType is not null
            || (nested.Count == 0 ? !symbol.IsSealed : !IsClosed(symbol)))
        {
            diagnostics.Add(MajalDiagnostics.AggregateShape, symbol, symbol.Name);
            return null;
        }

        var properties = ReadProperties(symbol, diagnostics);
        var id = properties.FirstOrDefault(p => p.Name == "Id");
        if (id is not { Type: { Kind: ValueKind.ValueObject, IsNullable: false } })
        {
            diagnostics.Add(MajalDiagnostics.MissingId, symbol, symbol.Name);
            return null;
        }

        var states = new List<StateModel>();
        foreach (var state in nested)
        {
            ct.ThrowIfCancellationRequested();
            if (PartialDeclarations.FindNonPartial(state, ct) is not null)
            {
                diagnostics.Add(MajalDiagnostics.NotPartial, state, state.Name);
                continue;
            }

            if (!state.IsRecord || !state.IsSealed || !SymbolEqualityComparer.Default.Equals(state.BaseType, symbol))
            {
                diagnostics.Add(MajalDiagnostics.StateShape, state, state.Name, symbol.Name);
                continue;
            }

            var stored = StoredNameOf(state);
            if (states.Any(s => s.StoredName == stored)) diagnostics.Add(MajalDiagnostics.DuplicateState, state, symbol.Name, stored);
            states.Add(new StateModel(state.Name, state.ToFullyQualifiedName(), stored, new(ReadProperties(state, diagnostics)), ReadInvariants(state)));
        }

        foreach (var column in states.SelectMany(s => s.Properties).GroupBy(p => p.Name))
        {
            if (column.Select(p => p.Type with { IsNullable = false }).Distinct().Count() > 1 || properties.Any(p => p.Name == column.Key))
                diagnostics.Add(MajalDiagnostics.ColumnConflict, symbol, symbol.Name, column.Key);
        }

        foreach (var type in nested.Prepend(symbol)) CheckMarkers(type, symbol, diagnostics);

        if (nested.Count == 0)
            states.Add(new StateModel(symbol.Name, symbol.ToFullyQualifiedName(), SingleState, new([]), new([])));

        return new AggregateModel(TypeShape.From(symbol), symbol.DeclaredAccessibility == Microsoft.CodeAnalysis.Accessibility.Public ? "public" : "internal",
            Names.Snake(symbol.Name), id.Type, nested.Count > 0, new(properties), ReadInvariants(symbol), new(states));
    }

    /// <summary>
    /// Whatever others can call to start or change an aggregate says so with [Factory] or [Transition], and nothing else
    /// does, so the markers can be trusted when reading the code.
    /// </summary>
    private static void CheckMarkers(INamedTypeSymbol type, INamedTypeSymbol aggregate, Diagnostics diagnostics)
    {
        foreach (var method in type.GetMembers().OfType<IMethodSymbol>().Where(m => m.MethodKind == MethodKind.Ordinary))
        {
            var decides = DecidesOn(method.ReturnType, aggregate);
            var expected = method.IsStatic ? "Factory" : "Transition";
            foreach (var marker in new[] { "Factory", "Transition" })
            {
                if (method.HasMajalAttribute(marker + "Attribute") && !(decides && marker == expected))
                    diagnostics.Report(MajalDiagnostics.MisplacedMarker, method, type.Name, method.Name, marker, marker == "Factory" ? "a static" : "an instance", aggregate.Name);
            }

            if (decides && method.DeclaredAccessibility != Microsoft.CodeAnalysis.Accessibility.Private
                && !method.HasMajalAttribute("FactoryAttribute") && !method.HasMajalAttribute("TransitionAttribute"))
                diagnostics.Report(MajalDiagnostics.UnmarkedDecision, method, type.Name, method.Name, expected);
        }
    }

    private static bool DecidesOn(ITypeSymbol type, INamedTypeSymbol aggregate) =>
        type is INamedTypeSymbol { Name: "Decision", TypeArguments.Length: 1 } decision && decision.TypeArguments[0] is INamedTypeSymbol state && type.ContainingNamespace.ToDisplayString() == nameof(Majal)
        && (SymbolEqualityComparer.Default.Equals(state, aggregate) || SymbolEqualityComparer.Default.Equals(state.BaseType, aggregate));

    /// <summary>The name in <c>[State("...")]</c>, which outlives a rename of the type.</summary>
    public static string StoredNameOf(ITypeSymbol state) =>
        state.MajalAttribute("StateAttribute")?.ConstructorArguments.FirstOrDefault().Value as string ?? Names.Snake(state.Name);

    /// <summary>Read from the syntax, since Roslyn's own <c>IsClosed</c> is still marked experimental.</summary>
    private static bool IsClosed(INamedTypeSymbol symbol) => symbol.DeclaringSyntaxReferences
        .Any(r => r.GetSyntax() is TypeDeclarationSyntax type && type.Modifiers.Any(m => m.Text == "closed"));

    private static List<MemberFacts> ReadProperties(INamedTypeSymbol type, Diagnostics diagnostics)
    {
        var result = new List<MemberFacts>();
        foreach (var property in type.GetMembers().OfType<IPropertySymbol>())
        {
            if (property.IsStatic || property.IsIndexer || property.Name == "EqualityContract") continue;
            var isStored = property.SetMethod is not null || type.GetMembers().OfType<IFieldSymbol>()
                .Any(f => SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, property));
            if (!isStored) continue;
            if (property.SetMethod is not { IsInitOnly: true, DeclaredAccessibility: Microsoft.CodeAnalysis.Accessibility.Private })
                diagnostics.Add(MajalDiagnostics.OpenProperty, property, type.Name, property.Name);
            else
                result.Add(new MemberFacts(property.Name, TypeFacts.Of(property.Type)));
        }

        return result;
    }

    private static EquatableList<string> ReadInvariants(INamedTypeSymbol type) => new(type.GetMembers().OfType<IMethodSymbol>()
        .Where(m => m.HasMajalAttribute("InvariantAttribute")).Select(m => m.Name));
}
