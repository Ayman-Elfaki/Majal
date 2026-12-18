using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text;
using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Common.Analyzers;

/// <summary>
/// Validates <c>[Settings]</c> declarations at compile time (MJ030):
/// <list type="bullet">
/// <item>Target must be a concrete, non-generic, reachable class or record.</item>
/// <item>Target must define a <c>public static Default</c> property or a public constructor where all parameters have defaults.</item>
/// <item>The resolved <c>(Module, SectionKey)</c> pair must be unique across the assembly.</item>
/// </list>
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SettingsAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "MJ030";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: "Invalid [Settings] declaration",
        messageFormat: "{0}",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterCompilationStartAction(start =>
        {
            var settingsAttr = start.Compilation.GetTypeByMetadataName(KnownAttributes.Settings);
            if (settingsAttr is null) return;

            var graph = ModuleGraph.Create(start.Compilation);
            var seenKeys = new ConcurrentDictionary<(string Module, string Key), string>(/* default */);
            var errors = new ConcurrentBag<(Location? Location, string Message)>();

            start.RegisterSymbolAction(symbolContext =>
            {
                var type = (INamedTypeSymbol)symbolContext.Symbol;
                if (type.TypeKind != TypeKind.Class) return;

                var attr = type.GetAttributes()
                    .FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, settingsAttr));
                if (attr is null) return;

                var location = attr.ApplicationSyntaxReference?.GetSyntax(symbolContext.CancellationToken).GetLocation()
                    ?? type.Locations.FirstOrDefault();

                if (type.IsStatic || type.IsAbstract || type.IsGenericType || !ServiceRegistrationAnalyzer.IsReachable(type))
                {
                    errors.Add((location, $"[Settings] cannot be applied to '{type.Name}': target must be a concrete, non-generic, reachable class or record."));
                    return;
                }

                if (!HasDefaultFactory(type))
                {
                    errors.Add((location, $"[Settings] type '{type.Name}' must define a public static 'Default' property or a public constructor where every parameter has a default value."));
                    return;
                }

                var (module, key) = ResolveModuleAndKey(type, attr, graph);
                if (!seenKeys.TryAdd((module, key), type.Name))
                {
                    var existing = seenKeys[(module, key)];
                    errors.Add((location, $"Duplicate [Settings] key '{module}:{key}' on '{type.Name}' (already declared on '{existing}')."));
                }
            }, SymbolKind.NamedType);

            start.RegisterCompilationEndAction(end =>
            {
                foreach (var (location, message) in errors)
                {
                    end.ReportDiagnostic(Diagnostic.Create(Rule, location, message));
                }
            });
        });
    }

    public static bool HasDefaultFactory(INamedTypeSymbol type)
    {
        foreach (var member in type.GetMembers("Default"))
        {
            if (member is IPropertySymbol { IsStatic: true, DeclaredAccessibility: Accessibility.Public, GetMethod: not null } prop &&
                SymbolEqualityComparer.Default.Equals(prop.Type, type))
            {
                return true;
            }
        }

        return type.InstanceConstructors.Any(c =>
            !c.IsStatic &&
            c.DeclaredAccessibility == Accessibility.Public &&
            c.Parameters.All(p => p.HasExplicitDefaultValue));
    }

    public static (string Module, string Key) ResolveModuleAndKey(INamedTypeSymbol type, AttributeData attr, ModuleGraph graph)
    {
        string? explicitModule = null;
        foreach (var arg in attr.NamedArguments)
        {
            if (arg.Key == "Module" && arg.Value.Value is string m && !string.IsNullOrWhiteSpace(m))
                explicitModule = m.Trim();
        }

        var module = explicitModule
            ?? (type.ContainingNamespace.IsGlobalNamespace ? null : graph.FindModuleForNamespace(type.ContainingNamespace.ToDisplayString())?.Name)
            ?? "default";
        module = module.ToLowerInvariant();

        var explicitKey = attr.ConstructorArguments.Length == 1 && attr.ConstructorArguments[0].Value is string k && !string.IsNullOrWhiteSpace(k)
            ? k.Trim()
            : null;
        var key = (explicitKey ?? InferSectionKey(type.Name)).ToLowerInvariant();

        return (module, key);
    }

    public static string InferSectionKey(string typeName)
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
}
