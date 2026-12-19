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
    public readonly record struct SettingsRegistration(
        string TypeName,
        string Module,
        string SectionKey,
        bool Scoped,
        string DefaultExpression,
        string ValidateExpression,
        bool ValidateIsBlock);

    private const string ServiceCollection = "Microsoft.Extensions.DependencyInjection.IServiceCollection";
    private const string MajalBuilder = "Majal.IMajalBuilder";
    private const string MajalModuleInterface = "Majal.IMajalModule";
    private const string DbContextType = "Microsoft.EntityFrameworkCore.DbContext";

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

        var hasServiceRegistrations = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => node is ClassDeclarationSyntax { AttributeLists.Count: > 0 },
                static (syntax, ct) => HasServiceRegistration(syntax.SemanticModel.GetDeclaredSymbol(syntax.Node, ct) as INamedTypeSymbol))
            .Where(static has => has)
            .WithTrackingName(System.Runtime.CompilerServices.TrackingNames.Extract)
            .Collect()
            .Select(static (items, _) => !items.IsDefaultOrEmpty && items.Length > 0);

        var settingsInfo = context.CompilationProvider.Select(static (compilation, _) =>
        {
            var settingsAttr = compilation.GetTypeByMetadataName(KnownAttributes.Settings);
            if (settingsAttr is null ||
                compilation.GetTypeByMetadataName(ServiceCollection) is null ||
                compilation.GetTypeByMetadataName(MajalBuilder) is null)
            {
                return (Settings: new EquatableList<SettingsRegistration>([]), SingleDbContext: (string?)null);
            }

            var graph = ModuleGraph.Create(compilation);
            var settingsList = new List<SettingsRegistration>();
            CollectSettings(compilation.Assembly.GlobalNamespace, settingsAttr, graph, settingsList);
            if (settingsList.Count == 0)
                return (Settings: new EquatableList<SettingsRegistration>([]), SingleDbContext: (string?)null);

            var orderedSettings = settingsList
                .OrderBy(s => s.Module, StringComparer.Ordinal)
                .ThenBy(s => s.SectionKey, StringComparer.Ordinal)
                .ThenBy(s => s.TypeName, StringComparer.Ordinal)
                .ToList();

            var dbContextSymbol = compilation.GetTypeByMetadataName(DbContextType);
            string? singleDbContext = null;
            if (dbContextSymbol is not null)
            {
                var contexts = new List<string>();
                CollectConcreteDbContexts(compilation.Assembly.GlobalNamespace, dbContextSymbol, contexts);
                if (contexts.Count == 1)
                    singleDbContext = contexts[0];
            }

            return (Settings: new EquatableList<SettingsRegistration>(orderedSettings), SingleDbContext: singleDbContext);
        }).WithTrackingName(System.Runtime.CompilerServices.TrackingNames.Resolve);

        var hasModules = context.CompilationProvider.Select(static (compilation, _) =>
        {
            var serviceCollection = compilation.GetTypeByMetadataName(ServiceCollection);
            if (serviceCollection is null || compilation.GetTypeByMetadataName(MajalBuilder) is null)
                return false;

            var moduleInterface = compilation.GetTypeByMetadataName(MajalModuleInterface);
            var moduleAttr = compilation.GetTypeByMetadataName(KnownAttributes.Module);
            return HasAnyModule(compilation.Assembly.GlobalNamespace, serviceCollection, moduleInterface, moduleAttr);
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

        context.RegisterSourceOutput(reactions.Combine(hasServiceRegistrations).Combine(hasModules).Combine(settingsInfo).Combine(target), static (ctx, source) =>
        {
            var ((((registrations, hasServices), hasAnyModule), (settings, singleDbContext)), (assemblyIdentifier, valueObjectExtensionsClass)) = source;
            if (assemblyIdentifier is null || valueObjectExtensionsClass is null) return;

            var ordered = registrations.IsDefaultOrEmpty
                ? new List<Registration>()
                : registrations.Distinct()
                    .OrderBy(r => r.Reaction, StringComparer.Ordinal)
                    .ThenBy(r => r.Contract, StringComparer.Ordinal)
                    .ToList();

            ctx.AddSource("MajalAssemblyRegistration.g.cs",
                SourceText.From(
                    new MajalAssemblyRegistrationTemplate(
                        assemblyIdentifier,
                        valueObjectExtensionsClass,
                        ordered,
                        hasAnyModule,
                        hasServices,
                        settings.ToList(),
                        singleDbContext).TransformText(),
                    Encoding.UTF8));
        });
    }

    private static bool HasAnyModule(
        INamespaceSymbol ns,
        INamedTypeSymbol serviceCollection,
        INamedTypeSymbol? moduleInterface,
        INamedTypeSymbol? moduleAttr)
    {
        foreach (var type in ns.GetTypeMembers())
        {
            if (HasAnyModuleType(type, serviceCollection, moduleInterface, moduleAttr))
                return true;
        }

        foreach (var childNs in ns.GetNamespaceMembers())
        {
            if (HasAnyModule(childNs, serviceCollection, moduleInterface, moduleAttr))
                return true;
        }

        return false;
    }

    private static bool HasAnyModuleType(
        INamedTypeSymbol type,
        INamedTypeSymbol serviceCollection,
        INamedTypeSymbol? moduleInterface,
        INamedTypeSymbol? moduleAttr)
    {
        if (!type.IsGenericType && IsReachable(type))
        {
            var implementsInterface = moduleInterface is not null &&
                type.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, moduleInterface));
            var hasModuleAttribute = moduleAttr is not null &&
                type.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, moduleAttr));

            if ((implementsInterface || hasModuleAttribute) && HasConfigureServicesMethod(type, serviceCollection))
                return true;
        }

        foreach (var nested in type.GetTypeMembers())
        {
            if (HasAnyModuleType(nested, serviceCollection, moduleInterface, moduleAttr))
                return true;
        }

        return false;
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

    private static void CollectSettings(
        INamespaceSymbol ns,
        INamedTypeSymbol settingsAttr,
        ModuleGraph graph,
        List<SettingsRegistration> found)
    {
        foreach (var type in ns.GetTypeMembers())
        {
            CollectSettingsType(type, settingsAttr, graph, found);
        }

        foreach (var childNs in ns.GetNamespaceMembers())
        {
            CollectSettings(childNs, settingsAttr, graph, found);
        }
    }

    private static void CollectSettingsType(
        INamedTypeSymbol type,
        INamedTypeSymbol settingsAttr,
        ModuleGraph graph,
        List<SettingsRegistration> found)
    {
        if (type.TypeKind == TypeKind.Class && !type.IsAbstract && !type.IsStatic && !type.IsGenericType && IsReachable(type))
        {
            var attr = type.GetAttributes()
                .FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, settingsAttr));
            if (attr is not null && TryGetDefaultExpression(type, out var defaultExpr))
            {
                string? explicitModule = null;
                var scoped = false;
                foreach (var arg in attr.NamedArguments)
                {
                    if (arg.Key == "Module" && arg.Value.Value is string m && !string.IsNullOrWhiteSpace(m))
                        explicitModule = m.Trim();
                    else if (arg.Key == "Scoped" && arg.Value.Value is bool b)
                        scoped = b;
                }

                var module = (explicitModule
                    ?? (type.ContainingNamespace.IsGlobalNamespace ? null : graph.FindModuleForNamespace(type.ContainingNamespace.ToDisplayString())?.Name)
                    ?? "default").ToLowerInvariant();

                var explicitKey = attr.ConstructorArguments.Length == 1 && attr.ConstructorArguments[0].Value is string k && !string.IsNullOrWhiteSpace(k)
                    ? k.Trim()
                    : null;
                var sectionKey = (explicitKey ?? InferSectionKey(type.Name)).ToLowerInvariant();

                var (validateExpr, isBlock) = GetValidateExpression(type);
                var fqType = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                found.Add(new SettingsRegistration(fqType, module, sectionKey, scoped, defaultExpr, validateExpr, isBlock));
            }
        }

        foreach (var nested in type.GetTypeMembers())
        {
            CollectSettingsType(nested, settingsAttr, graph, found);
        }
    }

    private static bool TryGetDefaultExpression(INamedTypeSymbol type, out string expression)
    {
        var fqType = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        foreach (var member in type.GetMembers("Default"))
        {
            if (member is IPropertySymbol { IsStatic: true, DeclaredAccessibility: Accessibility.Public, GetMethod: not null } prop &&
                SymbolEqualityComparer.Default.Equals(prop.Type, type))
            {
                expression = $"{fqType}.Default";
                return true;
            }
        }

        if (type.InstanceConstructors.Any(c =>
                !c.IsStatic &&
                c.DeclaredAccessibility == Accessibility.Public &&
                c.Parameters.All(p => p.HasExplicitDefaultValue)))
        {
            expression = $"new {fqType}()";
            return true;
        }

        expression = string.Empty;
        return false;
    }

    private static (string Expression, bool IsBlock) GetValidateExpression(INamedTypeSymbol type)
    {
        foreach (var member in type.GetMembers("Validated"))
        {
            if (member is IMethodSymbol { IsStatic: false, DeclaredAccessibility: Accessibility.Public, Arity: 0, Parameters.Length: 0 } method &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType, type))
            {
                return ("values.Validated()", false);
            }
        }

        foreach (var member in type.GetMembers("Validate"))
        {
            if (member is IMethodSymbol { IsStatic: false, DeclaredAccessibility: Accessibility.Public, Arity: 0, Parameters.Length: 0, ReturnsVoid: true })
            {
                return ("values.Validate(); return values;", true);
            }
        }

        return ("values", false);
    }

    private static string InferSectionKey(string typeName)
    {
        const string suffix = "Settings";
        var stem = typeName.Length > suffix.Length && typeName.EndsWith(suffix, StringComparison.Ordinal)
            ? typeName.Substring(0, typeName.Length - suffix.Length)
            : typeName;

        var builder = new StringBuilder(stem.Length + 4);
        for (var i = 0; i < stem.Length; i++)
        {
            var c = stem[i];
            if (char.IsUpper(c) && i > 0 &&
                (char.IsLower(stem[i - 1]) || (i + 1 < stem.Length && char.IsLower(stem[i + 1]))))
            {
                builder.Append('_');
            }

            builder.Append(char.ToLowerInvariant(c));
        }

        return builder.ToString();
    }

    private static void CollectConcreteDbContexts(INamespaceSymbol ns, INamedTypeSymbol dbContextSymbol, List<string> contexts)
    {
        foreach (var type in ns.GetTypeMembers())
        {
            if (type.TypeKind == TypeKind.Class && !type.IsAbstract && !type.IsStatic && !type.IsGenericType && IsReachable(type))
            {
                for (var current = type.BaseType; current is not null; current = current.BaseType)
                {
                    if (SymbolEqualityComparer.Default.Equals(current, dbContextSymbol))
                    {
                        contexts.Add(type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
                        break;
                    }
                }
            }

            CollectNestedDbContexts(type, dbContextSymbol, contexts);
        }

        foreach (var childNs in ns.GetNamespaceMembers())
        {
            CollectConcreteDbContexts(childNs, dbContextSymbol, contexts);
        }
    }

    private static void CollectNestedDbContexts(INamedTypeSymbol type, INamedTypeSymbol dbContextSymbol, List<string> contexts)
    {
        foreach (var nested in type.GetTypeMembers())
        {
            if (nested.TypeKind == TypeKind.Class && !nested.IsAbstract && !nested.IsStatic && !nested.IsGenericType && IsReachable(nested))
            {
                for (var current = nested.BaseType; current is not null; current = current.BaseType)
                {
                    if (SymbolEqualityComparer.Default.Equals(current, dbContextSymbol))
                    {
                        contexts.Add(nested.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
                        break;
                    }
                }
            }

            CollectNestedDbContexts(nested, dbContextSymbol, contexts);
        }
    }

    private static bool HasServiceRegistration(INamedTypeSymbol? type)
    {
        if (type is null || type.IsAbstract || type.IsStatic || type.IsGenericType || !IsReachable(type))
            return false;

        foreach (var attr in type.GetAttributes())
        {
            var attrClass = attr.AttributeClass;
            if (attrClass is not { ContainingNamespace: { Name: KnownAttributes.Namespace } ns } ||
                !ns.ContainingNamespace.IsGlobalNamespace)
            {
                continue;
            }

            if (attrClass.MetadataName is "ScopedAttribute" or "SingletonAttribute" or "TransientAttribute")
                return true;

            if (attrClass.MetadataName is "ScopedAttribute`1" or "SingletonAttribute`1" or "TransientAttribute`1" &&
                attrClass.TypeArguments.Length == 1 &&
                attrClass.TypeArguments[0] is INamedTypeSymbol namedContract &&
                ImplementsOrInherits(type, namedContract))
            {
                return true;
            }
        }

        return false;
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
