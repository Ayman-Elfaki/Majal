using Microsoft.CodeAnalysis;

namespace Majal.Common.Abstractions;

/// <summary>An entity: a positional record with an id, in a table below its aggregate.</summary>
public sealed record EntityModel(TypeShape Shape, string Accessibility, TypeFacts Id, EquatableList<MemberFacts> Properties, EquatableList<string> Invariants)
{
    /// <summary>The columns besides the id and the position.</summary>
    public IEnumerable<ColumnModel> Columns() =>
        Properties.Where(p => p.Name != "Id").Select(p => new ColumnModel(p.Name, p.Type, true, p.Type.IsNullable));

    public static EntityModel? Extract(INamedTypeSymbol symbol, Diagnostics diagnostics, CancellationToken ct)
    {
        var properties = TypeFacts.MembersOf(symbol).ToList();
        var stored = symbol.GetMembers().OfType<IPropertySymbol>().Where(AggregateModel.IsStored).ToList();
        var id = properties.FirstOrDefault(p => p.Name == "Id")?.Type;
        if (!symbol.IsRecord || symbol.IsValueType || !symbol.IsSealed || symbol.IsGenericType || symbol.ContainingType is not null
            || id is not { Kind: ValueKind.ValueObject, IsNullable: false } || stored.Any(p => properties.All(q => q.Name != p.Name))
            || properties.Any(p => p.Type.HoldsEntities))
        {
            diagnostics.Add(MajalDiagnostics.EntityShape, symbol, symbol.Name);
            return null;
        }

        AggregateModel.CheckNames(symbol, ["Key", "Position", "ParentId"], diagnostics);
        return new EntityModel(TypeShape.From(symbol), symbol.DeclaredAccessibility == Microsoft.CodeAnalysis.Accessibility.Public ? "public" : "internal",
            id, new(properties), AggregateModel.ReadInvariants(symbol));
    }
}
