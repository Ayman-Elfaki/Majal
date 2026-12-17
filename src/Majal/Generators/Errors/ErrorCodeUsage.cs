using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Majal.Generators.Errors;

/// <summary>
/// Reads the error code a call passes to Majal: the constant <c>code</c> argument of a <c>Guard</c> method or of the
/// constructor of <c>DomainException</c> (or a type derived from it), with its <c>message</c> when that is constant too.
/// </summary>
internal static class ErrorCodeUsage
{
    private static readonly Regex SnakeCasePattern = new("^[a-z][a-z0-9]*(_[a-z0-9]+)*$", RegexOptions.CultureInvariant);

    /// <summary>The codes Majal itself throws, so a front end can translate them too.</summary>
    public static readonly string[] BuiltIn =
    [
        "conflict", "domain_rule", "forbidden", "invalid", "invalid_email", "invalid_slug", "invalid_url",
        "missing_translations", "negative", "not_positive", "not_unique", "out_of_scope", "required", "too_long"
    ];

    public static bool IsSnakeCase(string code) => SnakeCasePattern.IsMatch(code);

    /// <summary>The code and message of <paramref name="operation"/>, when it passes a constant code to Majal.</summary>
    public static (string Code, string? Message, Location Location)? Read(IOperation? operation)
    {
        var (method, arguments) = operation switch
        {
            IInvocationOperation invocation => (invocation.TargetMethod, invocation.Arguments),
            IObjectCreationOperation creation when creation.Constructor is { } constructor => (constructor, creation.Arguments),
            _ => (null, default)
        };

        if (method is null || !IsMajalThrower(method)) return null;

        string? code = null;
        string? message = null;
        Location? location = null;
        foreach (var argument in arguments)
        {
            if (argument.Parameter is not { } parameter || argument.ArgumentKind == ArgumentKind.DefaultValue) continue;
            if (parameter.Name == "code" && argument.Value.ConstantValue is { HasValue: true, Value: string value })
            {
                code = value;
                location = argument.Syntax.GetLocation();
            }
            else if (parameter.Name == "message" && argument.Value.ConstantValue is { HasValue: true, Value: string text })
            {
                message = text;
            }
        }

        return code is null || location is null ? null : (code, message, location);
    }

    private static bool IsMajalThrower(IMethodSymbol method)
    {
        var type = method.ContainingType;
        if (method.MethodKind == MethodKind.Constructor)
        {
            for (var current = type; current is not null; current = current.BaseType)
                if (IsMajal(current, "DomainException")) return true;
            return false;
        }

        return IsMajal(type, "Guard");
    }

    private static bool IsMajal(INamedTypeSymbol? type, string name) =>
        type is { Name: var n, ContainingNamespace: { Name: "Majal", ContainingNamespace.IsGlobalNamespace: true } } && n == name;
}
