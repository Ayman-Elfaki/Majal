using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majal.Generators.Sdk;

/// <summary>A state of an aggregate. <paramref name="Properties"/> are those it declares itself.</summary>
internal sealed record StateModel(string TypeName, string FullName, string StoredName, bool IsHidden, EquatableList<MemberFacts> Properties, EquatableList<string> Invariants, WaitModel? Wait = null);

/// <summary>A column of the row: a property of the aggregate, or of some of its states.</summary>
/// <param name="IsShared">Whether every state has it, so it is read from the aggregate itself.</param>
internal sealed record ColumnModel(string Name, TypeFacts Type, bool IsShared, bool IsNullable);

/// <summary>What only one aggregate in these states may have; in any state when there are none.</summary>
internal sealed record UniqueModel(EquatableList<string> Properties, EquatableList<string> States);

/// <summary>An aggregate as every generator sees it.</summary>
internal sealed record AggregateModel(
    TypeShape Shape, string Accessibility, string Name, TypeFacts Id, bool IsWorkflow, bool HasStates, bool IsAudited, EquatableList<string> ScopeKeys,
    EquatableList<MemberFacts> Properties, EquatableList<string> Invariants, EquatableList<StateModel> States, EquatableList<UniqueModel> Uniques)
{
    public const string SingleState = "active";

    public string RowName => Shape.Name + "Row";

    public string FullRowName => FullRowNameOf(Shape);

    public static string FullRowNameOf(TypeShape shape) => $"global::{(shape.Namespace is null ? "" : shape.Namespace + ".")}{shape.Name}Row";

    public bool HasDeadline => States.Any(s => s.Wait is not null);

    /// <summary>A workflow is an aggregate that also follows events.</summary>
    public static bool IsAggregate(ISymbol symbol) => symbol.HasMajalAttribute("AggregateAttribute") || symbol.HasMajalAttribute("WorkflowAttribute");

    /// <summary>For the attribute that <paramref name="symbol"/> has besides [Workflow]: that one is generated already.</summary>
    public static AggregateModel? ExtractPlain(INamedTypeSymbol symbol, Diagnostics diagnostics, CancellationToken ct) =>
        symbol.HasMajalAttribute("WorkflowAttribute") ? null : Extract(symbol, diagnostics, ct);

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
        // A nested record of the aggregate is meant to be a state, also when its attribute was forgotten.
        var nested = symbol.GetTypeMembers()
            .Where(t => t.HasMajalAttribute("StateAttribute") || SymbolEqualityComparer.Default.Equals(t.BaseType, symbol)).ToList();
        if (!symbol.IsRecord || symbol.IsValueType || symbol.IsGenericType || symbol.ContainingType is not null || HasParameters(symbol)
            || (nested.Count == 0 ? !symbol.IsSealed : !IsClosed(symbol)))
        {
            diagnostics.Add(MajalDiagnostics.AggregateShape, symbol, symbol.Name);
            return null;
        }

        var isWorkflow = symbol.HasMajalAttribute("WorkflowAttribute");
        if (isWorkflow && nested.Count == 0)
        {
            diagnostics.Add(MajalDiagnostics.WorkflowShape, symbol, symbol.Name);
            return null;
        }

        var properties = ReadProperties(symbol);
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

            if (!state.IsRecord || !state.IsSealed || HasParameters(state) || !state.HasMajalAttribute("StateAttribute") || !SymbolEqualityComparer.Default.Equals(state.BaseType, symbol))
            {
                diagnostics.Add(MajalDiagnostics.StateShape, state, state.Name, symbol.Name);
                continue;
            }

            var stored = StoredNameOf(state);
            if (states.Any(s => s.StoredName == stored)) diagnostics.Add(MajalDiagnostics.DuplicateState, state, symbol.Name, stored);
            states.Add(new StateModel(state.Name, state.ToFullyQualifiedName(), stored, IsHidden(state), new(ReadProperties(state)), ReadInvariants(state), isWorkflow ? WorkflowModel.WaitOf(state) : null));
        }

        CheckNames(symbol, ["Version", "State", "Start", "Row"], diagnostics);
        foreach (var state in nested) CheckNames(state, ["Version", "State", "Become", "Becoming"], diagnostics);
        foreach (var type in isWorkflow ? nested.Append(symbol) : []) CheckNames(type, ["Deadline", WorkflowModel.TimeoutSlice], diagnostics);

        var audited = (symbol.MajalAttribute("AggregateAttribute") ?? symbol.MajalAttribute("WorkflowAttribute"))?.NamedArguments.Any(a => a is { Key: "Auditable", Value.Value: true }) ?? false;
        foreach (var type in audited ? nested.Append(symbol) : [])
            CheckNames(type, ["CreatedAt", "CreatedBy", "UpdatedAt", "UpdatedBy"], diagnostics);
        foreach (var type in nested.Append(symbol))
            CheckEntities(type, symbol, diagnostics);

        foreach (var column in states.SelectMany(s => s.Properties).GroupBy(p => p.Name))
        {
            if (column.Select(p => p.Type with { IsNullable = false }).Distinct().Count() > 1 || properties.Any(p => p.Name == column.Key))
                diagnostics.Add(MajalDiagnostics.ColumnConflict, symbol, symbol.Name, column.Key);
        }

        if (nested.Count == 0)
            states.Add(new StateModel(symbol.Name, symbol.ToFullyQualifiedName(), SingleState, false, new([]), new([])));

        return new AggregateModel(TypeShape.From(symbol), symbol.DeclaredAccessibility == Microsoft.CodeAnalysis.Accessibility.Public ? "public" : "internal",
            Names.Snake(symbol.Name), id.Type, isWorkflow, nested.Count > 0, audited,
            new(symbol.GetMembers().OfType<IPropertySymbol>().Where(p => p.HasMajalAttribute("ScopeKeyAttribute")).Select(p => p.Name)), new(properties), ReadInvariants(symbol), new(states), new(ReadUniques(symbol, nested, states)));
    }

    private static IEnumerable<UniqueModel> ReadUniques(INamedTypeSymbol aggregate, List<INamedTypeSymbol> nested, List<StateModel> states)
    {
        string[] all = [.. states.Select(s => s.StoredName)];
        string[] visible = [.. states.Where(s => !s.IsHidden).Select(s => s.StoredName)];
        return nested.Prepend(aggregate)
            .SelectMany(type => UniquesOf(type).Where(names => names.All(name => ProblemOfUnique(name, type) is null))
                .Select(names => (Names: names, States: SymbolEqualityComparer.Default.Equals(type, aggregate) ? visible : [StoredNameOf(type)])))
            .GroupBy(rule => string.Join(",", rule.Names.OrderBy(n => n, StringComparer.Ordinal)))
            .Select(same =>
            {
                string[] covered = [.. all.Where(state => same.Any(rule => rule.States.Contains(state)))];
                return new UniqueModel(new(same.First().Names), new(covered.Length == all.Length ? [] : covered));
            });
    }

    /// <summary>The names in each <c>[Unique]</c>.</summary>
    public static IEnumerable<string[]> UniquesOf(INamedTypeSymbol type) => type.GetAttributes()
        .Where(a => a.AttributeClass is { } attribute && Signatures.IsMajal(attribute, "UniqueAttribute"))
        .Select(a => a.ConstructorArguments.SelectMany(c => c.Kind == TypedConstantKind.Array ? c.IsNull ? [] : c.Values : [c]).Select(c => c.Value as string ?? "").ToArray());

    /// <summary>Why a property of an aggregate or a state cannot be unique, if so.</summary>
    public static string? ProblemOfUnique(string name, INamedTypeSymbol type)
    {
        var property = type.GetMembers(name).Concat(type.HasMajalAttribute("StateAttribute") ? type.BaseType!.GetMembers(name) : []).OfType<IPropertySymbol>().FirstOrDefault();
        return property is null || !IsStored(property) ? $"'{type.Name}' has no stored property '{name}'"
            : name == "Id" ? "an id is unique by itself"
            : TypeFacts.Of(property.Type).Kind is not (ValueKind.Scalar or ValueKind.ValueObject) ? $"'{name}' is not a single value"
            : null;
    }

    public static bool IsHidden(ITypeSymbol state) =>
        state.MajalAttribute("StateAttribute")?.NamedArguments.Any(a => a is { Key: "Hidden", Value.Value: true }) ?? false;

    private static void CheckEntities(INamedTypeSymbol type, INamedTypeSymbol aggregate, Diagnostics diagnostics)
    {
        foreach (var property in type.GetMembers().OfType<IPropertySymbol>().Where(IsStored))
        {
            var kind = Signatures.IsMajal(property.Type, "EntityList") ? "EntityList" : Signatures.IsMajal(property.Type, "AppendOnly") ? "AppendOnly" : null;
            if (kind is null) continue;
            var problem =
                property.Type.NullableAnnotation == NullableAnnotation.Annotated ? $"it cannot be null, use an empty {kind}"
                : !((INamedTypeSymbol)property.Type).TypeArguments[0].HasMajalAttribute("EntityAttribute") ? "it holds only [Entity] records"
                : kind == "AppendOnly" && !SymbolEqualityComparer.Default.Equals(type, aggregate) ? "a history belongs to the aggregate itself, since new entries would be lost with the state"
                : null;
            if (problem is not null) diagnostics.Add(MajalDiagnostics.EntitiesMisplaced, property, type.Name, property.Name, problem);
        }
    }

    /// <summary>The name in <c>[State("...")]</c>, which outlives a rename of the type.</summary>
    public static string StoredNameOf(ITypeSymbol state) =>
        state.MajalAttribute("StateAttribute")?.ConstructorArguments.FirstOrDefault().Value as string ?? Names.Snake(state.Name);

    /// <summary>Read from the syntax, since Roslyn's own <c>IsClosed</c> is still marked experimental.</summary>
    private static bool IsClosed(INamedTypeSymbol symbol) => symbol.DeclaringSyntaxReferences
        .Any(r => r.GetSyntax() is TypeDeclarationSyntax type && type.Modifiers.Any(m => m.Text == "closed"));

    private static bool HasParameters(INamedTypeSymbol symbol) => symbol.DeclaringSyntaxReferences
        .Any(r => r.GetSyntax() is TypeDeclarationSyntax { ParameterList: not null });

    public static void CheckNames(INamedTypeSymbol type, string[] reserved, Diagnostics diagnostics)
    {
        foreach (var member in type.GetMembers().Where(m => m is not IMethodSymbol && reserved.Contains(m.Name)))
            diagnostics.Add(MajalDiagnostics.ReservedName, member, type.Name, member.Name);
    }

    public static List<MemberFacts> ReadProperties(INamedTypeSymbol type) =>
        [.. type.GetMembers().OfType<IPropertySymbol>().Where(IsStored).Select(p => new MemberFacts(p.Name, TypeFacts.Of(p.Type)))];

    /// <summary>Whether the property holds data, unlike one that is computed from others.</summary>
    public static bool IsStored(IPropertySymbol property) =>
        !property.IsStatic && !property.IsIndexer && property.Name != "EqualityContract"
        && (property.SetMethod is not null || property.ContainingType.GetMembers().OfType<IFieldSymbol>()
            .Any(f => SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, property)));

    public static EquatableList<string> ReadInvariants(INamedTypeSymbol type) => new(type.GetMembers().OfType<IMethodSymbol>()
        .Where(m => m.HasMajalAttribute("InvariantAttribute") && Signatures.IsInvariant(m)).Select(m => m.Name));
}
