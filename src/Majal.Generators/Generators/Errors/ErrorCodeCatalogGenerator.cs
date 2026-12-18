using System.Text;
using Majal.Common.Abstractions;
using Majal.Generators.StateMachines;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majal.Generators.Errors;

/// <summary>
/// Emits <c>&lt;Assembly&gt;ErrorCodes</c>: a constant for every error code the project passes to <c>Guard</c> or a
/// <c>DomainException</c>, the <c>invalid_&lt;enum&gt;_transition</c> code of each <c>[StateMachine]</c> enum, and Majal's
/// own codes, with <c>All</c> listing them, so that a test can check a front end translates every one.
/// </summary>
[Generator]
public sealed class ErrorCodeCatalogGenerator : IIncrementalGenerator
{
    private const string GuardMetadataName = "Majal.Guard";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var used = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => node is InvocationExpressionSyntax { ArgumentList.Arguments.Count: > 0 }
                                        or BaseObjectCreationExpressionSyntax { ArgumentList.Arguments.Count: > 1 }
                                        or ConstructorInitializerSyntax { ArgumentList.Arguments.Count: > 1 }
                                        or PrimaryConstructorBaseTypeSyntax { ArgumentList.Arguments.Count: > 1 },
                static (syntax, ct) => ErrorCodeUsage.Read(syntax.SemanticModel.GetOperation(syntax.Node, ct))?.Code)
            .Where(static code => code is not null)
            .Select(static (code, _) => code!)
            .Collect();

        var transitions = context.SyntaxProvider
            .ForAttributeWithMetadataName($"{StateMachineGenerator.AttributeNamespace}.{StateMachineGenerator.AttributeName}",
                static (node, _) => node is EnumDeclarationSyntax,
                static (attributed, _) => $"invalid_{StateMachineGenerator.SnakeCase(attributed.TargetSymbol.Name)}_transition")
            .Collect();

        var target = context.CompilationProvider.Select(static (compilation, _) =>
            compilation.GetTypeByMetadataName(GuardMetadataName) is null ? null : compilation.AssemblyName ?? "App");

        context.RegisterSourceOutput(used.Combine(transitions).Combine(target), static (spc, source) =>
        {
            var ((codes, stateMachineCodes), assemblyName) = source;
            if (assemblyName is null) return;

            var all = codes.Concat(stateMachineCodes).Concat(ErrorCodeUsage.BuiltIn)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(c => c, StringComparer.Ordinal)
                .ToList();
            spc.AddSource("MajalErrorCodes.g.cs",
                SourceText.From(new ErrorCodeCatalogTemplate(Identifier(assemblyName), all).TransformText(), Encoding.UTF8));
        });
    }

    /// <summary>The assembly name as a C# identifier in Pascal case: <c>Hotel.Sales</c> becomes <c>HotelSales</c>.</summary>
    internal static string Identifier(string text)
    {
        var builder = new StringBuilder(text.Length);
        var upper = true;
        foreach (var c in text)
        {
            if (!char.IsLetterOrDigit(c))
            {
                upper = true;
                continue;
            }

            builder.Append(upper ? char.ToUpperInvariant(c) : c);
            upper = false;
        }

        if (builder.Length == 0 || char.IsDigit(builder[0])) builder.Insert(0, '_');
        return builder.ToString();
    }
}
