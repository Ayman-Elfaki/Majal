using Microsoft.CodeAnalysis;

namespace Majal.Common.Abstractions;

/// <summary>
/// The shapes that marked methods must have. Generators leave out a method of another shape and the analyzer reports it, so
/// the mistake shows up once instead of as an error in generated code.
/// </summary>
public static class Signatures
{
    public static bool IsInvariant(IMethodSymbol method) =>
        !method.IsStatic && method.Parameters.Length == 0 && method.TypeParameters.Length == 0 && IsMajal(method.ReturnType, "Refused");

    public static bool IsRule(IMethodSymbol method, string value) => TakesOnly(method, value) && IsMajal(method.ReturnType, "Refused");

    public static bool IsNormalizer(IMethodSymbol method, string value) => TakesOnly(method, value) && Name(method.ReturnType) == value;

    public static bool IsValidator(IMethodSymbol method, ITypeSymbol request) =>
        TakesOnly(method, Name(request)) && method.ReturnType is INamedTypeSymbol result && result.AllInterfaces.Prepend(result)
            .Any(i => i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T && IsMajal(i.TypeArguments[0], "Invalid"));

    public static bool IsResponder(IMethodSymbol method, IMethodSymbol handler) =>
        DecidedState(handler.ReturnType) is { } state && TakesOnly(method, Name(state)) && !method.ReturnsVoid
        && method.ReturnType.Name is not ("Task" or "ValueTask");

    /// <summary>The <c>T</c> of a <c>Decision&lt;T&gt;</c>, also inside a task.</summary>
    public static INamedTypeSymbol? DecidedState(ITypeSymbol? type)
    {
        if (type is INamedTypeSymbol { Name: "Task" or "ValueTask", TypeArguments.Length: 1 } task) type = task.TypeArguments[0];
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable) type = nullable.TypeArguments[0];
        return type is INamedTypeSymbol { TypeArguments.Length: 1 } decision && IsMajal(decision, "Decision") ? decision.TypeArguments[0] as INamedTypeSymbol : null;
    }

    public static bool IsMajal(ITypeSymbol? type, string name) => type?.Name == name && type.ContainingNamespace?.ToDisplayString() == nameof(Majal);

    private static bool TakesOnly(IMethodSymbol method, string type) =>
        method is { IsStatic: true, Parameters.Length: 1, TypeParameters.Length: 0 } && Name(method.Parameters[0].Type) == type;

    private static string Name(ITypeSymbol type) => type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToFullyQualifiedName();
}
