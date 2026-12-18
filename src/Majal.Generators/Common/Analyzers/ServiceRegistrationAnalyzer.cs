using System.Collections.Concurrent;
using System.Collections.Immutable;
using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Common.Analyzers;

/// <summary>
/// Validates <c>[Scoped]</c>, <c>[Singleton]</c>, and <c>[Transient]</c> service registrations at compile time:
/// <list type="bullet">
/// <item><c>MJ027</c> (Error): Target class is abstract, static, open generic, or inaccessible.</item>
/// <item><c>MJ028</c> (Error): Target class does not implement or derive from <c>TService</c>.</item>
/// <item><c>MJ029</c> (Warning): A <c>[Singleton]</c> service depends on a <c>[Scoped]</c> service (captive dependency).</item>
/// </list>
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ServiceRegistrationAnalyzer : DiagnosticAnalyzer
{
    public const string InvalidTargetId = "MJ027";
    public const string ContractNotImplementedId = "MJ028";
    public const string CaptiveDependencyId = "MJ029";

    private static readonly DiagnosticDescriptor InvalidTargetRule = new(
        id: InvalidTargetId,
        title: "Invalid service registration target",
        messageFormat: "[{0}] cannot be applied to '{1}': {2}",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor ContractNotImplementedRule = new(
        id: ContractNotImplementedId,
        title: "Service does not implement contract",
        messageFormat: "'{0}' does not implement or inherit from '{1}' declared in [{2}<{1}>]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor CaptiveDependencyRule = new(
        id: CaptiveDependencyId,
        title: "Captive dependency",
        messageFormat: "Singleton service '{0}' depends on scoped service '{1}' via parameter '{2}'",
        category: "Design",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(InvalidTargetRule, ContractNotImplementedRule, CaptiveDependencyRule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterCompilationStartAction(start =>
        {
            var compilation = start.Compilation;
            var scopedAttr = compilation.GetTypeByMetadataName(KnownAttributes.Scoped);
            var scopedOfTAttr = compilation.GetTypeByMetadataName(KnownAttributes.ScopedOfT);
            var singletonAttr = compilation.GetTypeByMetadataName(KnownAttributes.Singleton);
            var singletonOfTAttr = compilation.GetTypeByMetadataName(KnownAttributes.SingletonOfT);
            var transientAttr = compilation.GetTypeByMetadataName(KnownAttributes.Transient);
            var transientOfTAttr = compilation.GetTypeByMetadataName(KnownAttributes.TransientOfT);

            if (scopedAttr is null && scopedOfTAttr is null &&
                singletonAttr is null && singletonOfTAttr is null &&
                transientAttr is null && transientOfTAttr is null)
            {
                return;
            }

            var scopedTypes = new ConcurrentDictionary<ITypeSymbol, byte>(SymbolEqualityComparer.Default);
            var nonScopedTypes = new ConcurrentDictionary<ITypeSymbol, byte>(SymbolEqualityComparer.Default);
            var singletons = new ConcurrentBag<INamedTypeSymbol>();
            var enumerableOfT = compilation.GetSpecialType(SpecialType.System_Collections_Generic_IEnumerable_T);

            start.RegisterSymbolAction(symbolContext =>
            {
                var type = (INamedTypeSymbol)symbolContext.Symbol;
                if (type.TypeKind != TypeKind.Class) return;

                var hasSingleton = false;
                var invalidReason = GetInvalidTargetReason(type);

                foreach (var attr in type.GetAttributes())
                {
                    var attrClass = attr.AttributeClass;
                    if (attrClass is null) continue;

                    var (lifetime, isGeneric) = ClassifyAttribute(
                        attrClass, scopedAttr, scopedOfTAttr, singletonAttr, singletonOfTAttr, transientAttr, transientOfTAttr);
                    if (lifetime is null) continue;

                    var location = attr.ApplicationSyntaxReference?.GetSyntax(symbolContext.CancellationToken).GetLocation()
                        ?? type.Locations.FirstOrDefault();

                    if (invalidReason is not null)
                    {
                        var label = isGeneric ? $"{lifetime}<T>" : lifetime;
                        symbolContext.ReportDiagnostic(Diagnostic.Create(
                            InvalidTargetRule, location, label, type.Name, invalidReason));
                        continue;
                    }

                    ITypeSymbol contract = type;
                    if (isGeneric)
                    {
                        if (attrClass.TypeArguments.Length != 1) continue;
                        contract = attrClass.TypeArguments[0];
                        if (contract is not INamedTypeSymbol namedContract || !ImplementsOrInherits(type, namedContract))
                        {
                            symbolContext.ReportDiagnostic(Diagnostic.Create(
                                ContractNotImplementedRule, location, type.Name, contract.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat), lifetime));
                            continue;
                        }
                    }

                    if (lifetime == "Scoped")
                    {
                        scopedTypes.TryAdd(contract, 0);
                    }
                    else
                    {
                        nonScopedTypes.TryAdd(contract, 0);
                        if (lifetime == "Singleton")
                            hasSingleton = true;
                    }
                }

                if (hasSingleton && invalidReason is null)
                {
                    singletons.Add(type);
                }
            }, SymbolKind.NamedType);

            start.RegisterCompilationEndAction(end =>
            {
                if (scopedTypes.IsEmpty || singletons.IsEmpty) return;

                foreach (var singleton in singletons)
                {
                    var ctors = singleton.InstanceConstructors
                        .Where(c => !c.IsStatic && c.DeclaredAccessibility == Accessibility.Public)
                        .ToList();
                    if (ctors.Count == 0)
                    {
                        ctors = singleton.InstanceConstructors.Where(c => !c.IsStatic).ToList();
                    }

                    foreach (var ctor in ctors)
                    {
                        foreach (var parameter in ctor.Parameters)
                        {
                            var dependency = UnwrapEnumerable(parameter.Type, enumerableOfT);
                            if (dependency is null) continue;
                            if (!scopedTypes.ContainsKey(dependency) || nonScopedTypes.ContainsKey(dependency)) continue;

                            var location = parameter.Locations.FirstOrDefault() ?? ctor.Locations.FirstOrDefault();
                            end.ReportDiagnostic(Diagnostic.Create(
                                CaptiveDependencyRule,
                                location,
                                singleton.Name,
                                dependency.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                                parameter.Name));
                        }
                    }
                }
            });
        });
    }

    private static (string? Lifetime, bool IsGeneric) ClassifyAttribute(
        INamedTypeSymbol attrClass,
        INamedTypeSymbol? scoped,
        INamedTypeSymbol? scopedOfT,
        INamedTypeSymbol? singleton,
        INamedTypeSymbol? singletonOfT,
        INamedTypeSymbol? transient,
        INamedTypeSymbol? transientOfT)
    {
        var original = attrClass.OriginalDefinition;
        if (scoped is not null && SymbolEqualityComparer.Default.Equals(original, scoped)) return ("Scoped", false);
        if (scopedOfT is not null && SymbolEqualityComparer.Default.Equals(original, scopedOfT)) return ("Scoped", true);
        if (singleton is not null && SymbolEqualityComparer.Default.Equals(original, singleton)) return ("Singleton", false);
        if (singletonOfT is not null && SymbolEqualityComparer.Default.Equals(original, singletonOfT)) return ("Singleton", true);
        if (transient is not null && SymbolEqualityComparer.Default.Equals(original, transient)) return ("Transient", false);
        if (transientOfT is not null && SymbolEqualityComparer.Default.Equals(original, transientOfT)) return ("Transient", true);
        return (null, false);
    }

    private static string? GetInvalidTargetReason(INamedTypeSymbol type)
    {
        if (type.IsStatic) return "static classes cannot be registered in dependency injection";
        if (type.IsAbstract) return "abstract classes cannot be instantiated";
        if (type.IsGenericType) return "open generic classes are not supported";
        if (!IsReachable(type)) return "private, protected, file-local, or generic-nested types cannot be registered from generated code";
        return null;
    }

    public static bool IsReachable(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.ContainingType)
        {
            if (current.IsFileLocal || current.IsGenericType) return false;
            if (current.DeclaredAccessibility is Accessibility.Private or Accessibility.Protected
                or Accessibility.ProtectedAndInternal) return false;
        }

        return true;
    }

    public static bool ImplementsOrInherits(INamedTypeSymbol type, INamedTypeSymbol contract)
    {
        if (SymbolEqualityComparer.Default.Equals(type, contract)) return true;

        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, contract)) return true;
        }

        return type.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, contract));
    }

    private static ITypeSymbol? UnwrapEnumerable(ITypeSymbol type, INamedTypeSymbol enumerableOfT)
    {
        if (type is INamedTypeSymbol { IsGenericType: true, TypeArguments.Length: 1 } named &&
            SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, enumerableOfT))
        {
            return named.TypeArguments[0];
        }

        return type;
    }
}
