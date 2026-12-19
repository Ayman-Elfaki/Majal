using System.Text;
using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majal.Generators.Modularity;

/// <summary>
/// Emits <c>{Assembly}MajalModularityExtensions</c> containing <c>Add&lt;Assembly&gt;Services(this IServiceCollection)</c>,
/// <c>Add&lt;Assembly&gt;Modules(this IMajalBuilder)</c>, and <c>Add&lt;Assembly&gt;Modularity(this IMajalBuilder)</c>
/// for projects using <c>[Scoped]</c>/<c>[Singleton]</c>/<c>[Transient]</c>, <c>[Module]</c>, or <c>IMajalModule</c>
/// with zero EF Core dependency.
/// </summary>
[Generator]
public sealed class MajalModularityRegistrationGenerator : IIncrementalGenerator
{
    public readonly record struct ServiceRegistration(
        string Implementation,
        string Contract,
        string Lifetime,
        string? KeyLiteral,
        bool IsSelf,
        bool ForwardToSelf);

    private const string ServiceCollection = "Microsoft.Extensions.DependencyInjection.IServiceCollection";
    private const string MajalBuilder = "Majal.IMajalBuilder";
    private const string MajalModuleInterface = "Majal.IMajalModule";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var serviceRegistrations = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => node is ClassDeclarationSyntax { AttributeLists.Count: > 0 },
                static (syntax, ct) => ExtractServiceRegistrations(syntax.SemanticModel.GetDeclaredSymbol(syntax.Node, ct) as INamedTypeSymbol))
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
                return (string?)null;

            return Identifier(compilation.AssemblyName ?? "App");
        }).WithTrackingName(System.Runtime.CompilerServices.TrackingNames.Options);

        context.RegisterSourceOutput(serviceRegistrations.Combine(modules).Combine(target), static (ctx, source) =>
        {
            var ((services, moduleTypes), assemblyIdentifier) = source;
            if (assemblyIdentifier is null) return;

            var orderedServices = services.IsDefaultOrEmpty
                ? new List<ServiceRegistration>()
                : services.Distinct()
                    .OrderByDescending(s => s.IsSelf)
                    .ThenBy(s => s.Implementation, StringComparer.Ordinal)
                    .ThenBy(s => s.Contract, StringComparer.Ordinal)
                    .ThenBy(s => s.Lifetime, StringComparer.Ordinal)
                    .ThenBy(s => s.KeyLiteral ?? string.Empty, StringComparer.Ordinal)
                    .ToList();

            var orderedModules = moduleTypes.ToList();
            if (orderedServices.Count == 0 && orderedModules.Count == 0) return;

            ctx.AddSource($"{assemblyIdentifier}ModularityExtensions.g.cs",
                SourceText.From(
                    new MajalModularityRegistrationTemplate(
                        assemblyIdentifier,
                        orderedModules,
                        orderedServices).TransformText(),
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

    private static EquatableList<ServiceRegistration> ExtractServiceRegistrations(INamedTypeSymbol? type)
    {
        if (type is null || type.IsAbstract || type.IsStatic || type.IsGenericType || !IsReachable(type))
            return new EquatableList<ServiceRegistration>([]);

        var raw = new List<(string Lifetime, INamedTypeSymbol Contract, string? KeyLiteral, bool IsSelf)>();
        var unkeyedSelfLifetimes = new HashSet<string>(StringComparer.Ordinal);

        foreach (var attr in type.GetAttributes())
        {
            var attrClass = attr.AttributeClass;
            if (attrClass is not { ContainingNamespace: { Name: KnownAttributes.Namespace } ns } ||
                !ns.ContainingNamespace.IsGlobalNamespace)
            {
                continue;
            }

            var (lifetime, isGeneric) = attrClass.MetadataName switch
            {
                "ScopedAttribute" => ("Scoped", false),
                "ScopedAttribute`1" => ("Scoped", true),
                "SingletonAttribute" => ("Singleton", false),
                "SingletonAttribute`1" => ("Singleton", true),
                "TransientAttribute" => ("Transient", false),
                "TransientAttribute`1" => ("Transient", true),
                _ => ((string?)null, false)
            };
            if (lifetime is null) continue;

            var contract = type;
            if (isGeneric)
            {
                if (attrClass.TypeArguments.Length != 1 || attrClass.TypeArguments[0] is not INamedTypeSymbol namedContract)
                    continue;
                if (!ImplementsOrInherits(type, namedContract))
                    continue;
                contract = namedContract;
            }

            var keyLiteral = ReadKeyLiteral(attr);
            var isSelf = SymbolEqualityComparer.Default.Equals(contract, type);
            if (isSelf && keyLiteral is null)
            {
                unkeyedSelfLifetimes.Add(lifetime);
            }

            raw.Add((lifetime, contract, keyLiteral, isSelf));
        }

        if (raw.Count == 0)
            return new EquatableList<ServiceRegistration>([]);

        var implName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var results = new List<ServiceRegistration>(raw.Count);
        foreach (var (lifetime, contract, keyLiteral, isSelf) in raw)
        {
            var contractName = contract.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            var forwardToSelf = !isSelf &&
                                keyLiteral is null &&
                                lifetime is "Singleton" or "Scoped" &&
                                unkeyedSelfLifetimes.Contains(lifetime);
            results.Add(new ServiceRegistration(implName, contractName, lifetime, keyLiteral, isSelf, forwardToSelf));
        }

        return new EquatableList<ServiceRegistration>(results);
    }

    private static bool ImplementsOrInherits(INamedTypeSymbol type, INamedTypeSymbol contract)
    {
        if (SymbolEqualityComparer.Default.Equals(type, contract)) return true;

        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, contract)) return true;
        }

        return type.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, contract));
    }

    private static string? ReadKeyLiteral(AttributeData attr)
    {
        foreach (var arg in attr.NamedArguments)
        {
            if (arg.Key != "Key") continue;
            if (arg.Value.IsNull) return null;
            return FormatTypedConstant(arg.Value);
        }

        return null;
    }

    private static string? FormatTypedConstant(TypedConstant constant)
    {
        if (constant.Kind == TypedConstantKind.Type && constant.Value is ITypeSymbol typeSymbol)
            return $"typeof({typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)})";

        if (constant.Kind == TypedConstantKind.Enum && constant.Type is not null && constant.Value is not null)
        {
            var enumType = constant.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            var raw = Convert.ToString(constant.Value, System.Globalization.CultureInfo.InvariantCulture);
            return $"({enumType}){raw}";
        }

        return constant.Value switch
        {
            string s => Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(s, quote: true),
            char c => Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(c, quote: true),
            bool b => b ? "true" : "false",
            int i => i.ToString(System.Globalization.CultureInfo.InvariantCulture),
            uint ui => ui.ToString(System.Globalization.CultureInfo.InvariantCulture) + "u",
            long l => l.ToString(System.Globalization.CultureInfo.InvariantCulture) + "L",
            ulong ul => ul.ToString(System.Globalization.CultureInfo.InvariantCulture) + "UL",
            short sh => $"(short){sh.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
            ushort ush => $"(ushort){ush.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
            byte bt => $"(byte){bt.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
            sbyte sbt => $"(sbyte){sbt.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
            float f => f.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "f",
            double d => d.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "d",
            decimal m => m.ToString(System.Globalization.CultureInfo.InvariantCulture) + "m",
            _ => null
        };
    }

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
