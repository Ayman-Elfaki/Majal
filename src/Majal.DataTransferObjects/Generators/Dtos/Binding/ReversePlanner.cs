using Majal.Generators.Dtos.Model;

namespace Majal.Generators.Dtos.Binding;

/// <summary>
/// Works out which DTOs get <c>ToEntity</c> and which factory arguments it must take as parameters: those the DTO can't
/// supply, and nested DTOs whose own <c>ToEntity</c> needs parameters or doesn't exist.
/// </summary>
internal sealed class ReversePlanner
{
    private readonly Dictionary<DtoNode, List<ParamPlan>> _parameters = [];
    private readonly HashSet<DtoNode> _visiting = [];

    public bool CanReverse(DtoNode node)
    {
        if (!node.Directions.HasFlag(MapDirection.ToEntity) || node.Failed) return false;
        if (node.IsPolymorphic) return node.DerivedDtos.All(d => CanReverse(d) && Parameters(d).Count == 0);
        return node.Source.HasFactory;
    }

    public bool IsParameter(ReverseArg argument) =>
        argument.Kind == ArgKind.Parameter ||
        argument is { Kind: ArgKind.Nested, Child: { } child } && (!CanReverse(child) || Parameters(child).Count > 0);

    public IReadOnlyList<ParamPlan> Parameters(DtoNode node)
    {
        if (node.IsPolymorphic) return [];
        if (_parameters.TryGetValue(node, out var known)) return known;

        // A cycle (Parent.Children → Child.Parent) is assumed to need nothing while it is being worked out.
        if (!_visiting.Add(node)) return [];

        var parameters = node.Arguments.Where(IsParameter).Select(a => a.Parameter).ToList();
        _visiting.Remove(node);
        _parameters[node] = parameters;
        return parameters;
    }
}
