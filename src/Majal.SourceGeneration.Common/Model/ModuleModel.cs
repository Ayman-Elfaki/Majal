using Microsoft.CodeAnalysis;

namespace Majal.Common.Abstractions;

public sealed record ModuleModel(TypeShape Shape, string Name, EquatableList<string> DependsOn)
{
    public static ModuleModel Extract(INamedTypeSymbol symbol, Diagnostics diagnostics, CancellationToken ct) => new(
        TypeShape.From(symbol),
        symbol.MajalAttribute("ModuleAttribute")!.ConstructorArguments.FirstOrDefault().Value as string ?? Names.Snake(symbol.Name),
        new(symbol.GetAttributes().Where(a => a.AttributeClass is { Name: "DependsOnAttribute", TypeArguments.Length: 1 })
            .Select(a => a.AttributeClass!.TypeArguments[0].ToFullyQualifiedName())));
}

/// <summary>Something a module contains, as the call that describes it.</summary>
public sealed record ModuleItem(string Namespace, string Call);
