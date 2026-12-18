using System.Text;
using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majal.Generators.Registration;

/// <summary>
/// Emits <c>Add&lt;Assembly&gt;(this IMajalBuilder)</c>, which registers this assembly's value-object EF Core
/// conventions (<see cref="global::Majal.IMajalModelContributor"/>) and every
/// <c>IDomainEventReaction&lt;TEvent&gt;</c> / <c>IDomainEventReaction&lt;TEvent, TContext&gt;</c> declared in the project.
/// </summary>
[Generator]
public sealed class MajalAssemblyRegistrationGenerator : IIncrementalGenerator
{
    public readonly record struct Registration(string Reaction, string Contract, string DispatcherType);

    private const string ServiceCollection = "Microsoft.Extensions.DependencyInjection.IServiceCollection";
    private const string MajalBuilder = "Majal.IMajalBuilder";
    private const string MajalModuleInterface = "Majal.IMajalModule";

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

        var modules = context.CompilationProvider.Select(static (compilation, _) =>
        {
            var serviceCollection = compilation.GetTypeByMetadataName(ServiceCollection);
            if (serviceCollection is null || compilation.GetTypeByMetadataName(MajalBuilder) is null)
                return new EquatableList<string>([]);

            var moduleInterface = compilation.GetTypeByMetadataName(MajalModuleInterface);
            var moduleAttr = compilation.GetTypeByMetadataName(KnownAttributes.Module);
            var graph = ModuleGraph.Create(compilation);

            var found = new List<(string? ModuleName, string TypeName)>();
            var seenTypes = new HashSet<string>(StringComparer.Ordinal);
            CollectModules(compilation.Assembly.GlobalNamespace, serviceCollection, moduleInterface, moduleAttr, graph, found, seenTypes);
            if (found.Count == 0)
                return new EquatableList<string>([]);

            var byModuleName = found
                .Where(f => f.ModuleName is not null)
                .GroupBy(f => f.ModuleName!, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Select(x => x.TypeName).OrderBy(x => x, StringComparer.Ordinal).ToList(), StringComparer.Ordinal);

            var ordered = new List<string>(found.Count);
            foreach (var name in graph.TopologicalOrder(byModuleName.Keys))
            {
                ordered.AddRange(byModuleName[name]);
            }

            foreach (var ungrouped in found.Where(f => f.ModuleName is null).Select(f => f.TypeName).OrderBy(x => x, StringComparer.Ordinal))
            {
                ordered.Add(ungrouped);
            }

            return new EquatableList<string>(ordered);
        }).WithTrackingName(System.Runtime.CompilerServices.TrackingNames.Resolve);

        var target = context.CompilationProvider.Select(static (compilation, _) =>
        {
            if (compilation.GetTypeByMetadataName(ServiceCollection) is null ||
                compilation.GetTypeByMetadataName(MajalBuilder) is null)
                return (AssemblyIdentifier: (string?)null, ValueObjectExtensionsClass: (string?)null);

            var assemblyIdentifier = Identifier(compilation.AssemblyName ?? "App");
            var shadowed = compilation.GetTypesByMetadataName("Majal.ValueObjectExtensions")
                .Any(type => !SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly));
            var className = shadowed ? $"ValueObjectExtensions_{assemblyIdentifier}" : "ValueObjectExtensions";
            return (AssemblyIdentifier: (string?)assemblyIdentifier, ValueObjectExtensionsClass: (string?)className);
        }).WithTrackingName(System.Runtime.CompilerServices.TrackingNames.Options);

        context.RegisterSourceOutput(reactions.Combine(modules).Combine(target), static (ctx, source) =>
        {
            var ((registrations, moduleTypes), (assemblyIdentifier, valueObjectExtensionsClass)) = source;
            if (assemblyIdentifier is null || valueObjectExtensionsClass is null) return;

            var ordered = registrations.IsDefaultOrEmpty
                ? new List<Registration>()
                : registrations.Distinct()
                    .OrderBy(r => r.Reaction, StringComparer.Ordinal)
                    .ThenBy(r => r.Contract, StringComparer.Ordinal)
                    .ToList();

            ctx.AddSource("MajalAssemblyRegistration.g.cs",
                SourceText.From(
                    new MajalAssemblyRegistrationTemplate(assemblyIdentifier, valueObjectExtensionsClass, ordered, moduleTypes.ToList()).TransformText(),
                    Encoding.UTF8));
        });
    }

    private static void CollectModules(
        INamespaceSymbol ns,
        INamedTypeSymbol serviceCollection,
        INamedTypeSymbol? moduleInterface,
        INamedTypeSymbol? moduleAttr,
        ModuleGraph graph,
        List<(string? ModuleName, string TypeName)> found,
        HashSet<string> seenTypes)
    {
        foreach (var type in ns.GetTypeMembers())
        {
            CollectModuleType(type, serviceCollection, moduleInterface, moduleAttr, graph, found, seenTypes);
        }

        foreach (var childNs in ns.GetNamespaceMembers())
        {
            CollectModules(childNs, serviceCollection, moduleInterface, moduleAttr, graph, found, seenTypes);
        }
    }

    private static void CollectModuleType(
        INamedTypeSymbol type,
        INamedTypeSymbol serviceCollection,
        INamedTypeSymbol? moduleInterface,
        INamedTypeSymbol? moduleAttr,
        ModuleGraph graph,
        List<(string? ModuleName, string TypeName)> found,
        HashSet<string> seenTypes)
    {
        if (!type.IsGenericType && IsReachable(type))
        {
            var implementsInterface = moduleInterface is not null &&
                type.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, moduleInterface));
            var hasModuleAttribute = moduleAttr is not null &&
                type.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, moduleAttr));

            if ((implementsInterface || hasModuleAttribute) && HasConfigureServicesMethod(type, serviceCollection))
            {
                var fqName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                if (seenTypes.Add(fqName))
                {
                    var moduleInfo = graph.Modules.FirstOrDefault(m => SymbolEqualityComparer.Default.Equals(m.ClassSymbol, type));
                    found.Add((moduleInfo?.Name, fqName));
                }
            }
        }

        foreach (var nested in type.GetTypeMembers())
        {
            CollectModuleType(nested, serviceCollection, moduleInterface, moduleAttr, graph, found, seenTypes);
        }
    }

    private static bool HasConfigureServicesMethod(INamedTypeSymbol type, INamedTypeSymbol serviceCollection)
    {
        foreach (var member in type.GetMembers("ConfigureServices"))
        {
            if (member is IMethodSymbol
                {
                    IsStatic: true,
                    ReturnsVoid: true,
                    Arity: 0,
                    Parameters.Length: 1,
                    DeclaredAccessibility: Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal
                } method &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, serviceCollection))
            {
                return true;
            }
        }

        return false;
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
