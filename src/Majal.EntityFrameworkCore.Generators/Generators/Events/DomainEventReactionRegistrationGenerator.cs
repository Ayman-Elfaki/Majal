using System.Text;
using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majal.Generators.Events;

/// <summary>
/// Emits <c>Add&lt;Assembly&gt;DomainEventReactions(this IServiceCollection)</c>, which registers every
/// <c>IDomainEventReaction&lt;TEvent&gt;</c> and <c>IDomainEventReaction&lt;TEvent, TContext&gt;</c> declared in the project as a scoped service, so that a reaction can't be
/// written and then forgotten in the container (an unregistered reaction never runs, silently).
/// </summary>
[Generator]
public sealed class DomainEventReactionRegistrationGenerator : IIncrementalGenerator
{
    public readonly record struct Registration(string Reaction, string Contract, string DispatcherType);

    private const string ServiceCollection = "Microsoft.Extensions.DependencyInjection.IServiceCollection";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var reactions = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => node is ClassDeclarationSyntax { BaseList.Types.Count: > 0 }
                    or RecordDeclarationSyntax { BaseList.Types.Count: > 0 },
                static (syntax, ct) => Registrations(syntax.SemanticModel.GetDeclaredSymbol(syntax.Node, ct) as INamedTypeSymbol))
            .Where(static r => r.Count > 0)
            .SelectMany(static (r, _) => r)
            .WithTrackingName(System.Runtime.CompilerServices.TrackingNames.Extract)
            .Collect();

        var target = context.CompilationProvider.Select(static (compilation, _) =>
            compilation.GetTypeByMetadataName(ServiceCollection) is null ? null : compilation.AssemblyName ?? "App")
            .WithTrackingName(System.Runtime.CompilerServices.TrackingNames.Options);

        context.RegisterSourceOutput(reactions.Combine(target), static (ctx, source) =>
        {
            var (registrations, assemblyName) = source;
            if (assemblyName is null || registrations.IsDefaultOrEmpty) return;

            var ordered = registrations.Distinct()
                .OrderBy(r => r.Reaction, StringComparer.Ordinal)
                .ThenBy(r => r.Contract, StringComparer.Ordinal)
                .ToList();
            ctx.AddSource("MajalDomainEventReactionRegistrations.g.cs",
                SourceText.From(new DomainEventReactionRegistrationTemplate(Identifier(assemblyName), ordered).TransformText(), Encoding.UTF8));
        });
    }

    private static EquatableList<Registration> Registrations(INamedTypeSymbol? type)
    {
        if (type is null || type.IsAbstract || type.IsStatic || type.IsGenericType || !IsReachable(type))
            return new EquatableList<Registration>([]);

        var reaction = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        return new EquatableList<Registration>(type.AllInterfaces
            .Where(i => i.IsGenericType &&
                        i.MetadataName is "IDomainEventReaction`1" or "IDomainEventReaction`2" &&
                        i.ContainingNamespace is { Name: KnownAttributes.Namespace, ContainingNamespace.IsGlobalNamespace: true })
            .Select(i =>
            {
                var contract = i.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                var args = string.Join(", ", i.TypeArguments.Select(a => a.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));
                var dispatcher = $"global::Majal.MajalEventDispatcher<{args}>";
                return new Registration(reaction, contract, dispatcher);
            }));
    }

    // A private, protected, file-local or generic-nested reaction can't be named from the generated class.
    private static bool IsReachable(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.ContainingType)
        {
            if (current.IsFileLocal || current.IsGenericType) return false;
            if (current.DeclaredAccessibility is Accessibility.Private or Accessibility.Protected
                or Accessibility.ProtectedAndInternal) return false;
        }

        return true;
    }

    /// <summary>The assembly name as a C# identifier in Pascal case: <c>Hotel.Sales</c> becomes <c>HotelSales</c>.</summary>
    internal static string Identifier(string assemblyName)
    {
        var builder = new StringBuilder(assemblyName.Length);
        var upper = true;
        foreach (var c in assemblyName)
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
