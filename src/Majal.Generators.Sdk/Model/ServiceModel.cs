using Microsoft.CodeAnalysis;

namespace Majal.Generators.Sdk;

/// <summary>A type that services are registered for, as the calls that describe it.</summary>
internal sealed record ServiceModel(string? Namespace, EquatableList<string> Calls)
{
    public static ServiceModel? Extract(INamedTypeSymbol symbol, Diagnostics diagnostics, CancellationToken ct)
    {
        var name = symbol.ToFullyQualifiedName();
        var problem = symbol switch
        {
            { IsAbstract: true } or { IsStatic: true } => "it is abstract or static",
            { IsGenericType: true } => "it is generic",
            _ when IsPrivate(symbol) => "it is private",
            _ => null,
        };
        var calls = new List<string>();
        foreach (var attribute in symbol.GetAttributes().Where(a => a.AttributeClass?.ContainingNamespace?.ToDisplayString() == nameof(Majal)))
        {
            var isSingleton = attribute.NamedArguments.Any(a => a is { Key: "Singleton", Value.Value: true }) ? "true" : "false";
            if (attribute.AttributeClass is { Name: "ServiceAttribute" or "DomainServiceAttribute" }) calls.Add($"visitor.Service<{name}, {name}>({isSingleton});");
            if (attribute.AttributeClass is not { Name: "AdapterAttribute", TypeArguments: { Length: 1 } ports }) continue;
            if (!symbol.AllInterfaces.Contains(ports[0], SymbolEqualityComparer.Default)) problem ??= $"it does not implement '{ports[0].Name}'";
            calls.Add($"visitor.Service<{ports[0].ToFullyQualifiedName()}, {name}>({isSingleton});");
        }

        if (problem is null) return new ServiceModel(symbol.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : null, new(calls));
        diagnostics.Add(MajalDiagnostics.ServiceShape, symbol, symbol.Name, problem);
        return null;
    }

    private static bool IsPrivate(INamedTypeSymbol symbol)
    {
        for (var type = symbol; type is not null; type = type.ContainingType)
        {
            if (type.DeclaredAccessibility is Accessibility.Private or Accessibility.Protected or Accessibility.ProtectedAndInternal) return true;
        }

        return false;
    }
}
