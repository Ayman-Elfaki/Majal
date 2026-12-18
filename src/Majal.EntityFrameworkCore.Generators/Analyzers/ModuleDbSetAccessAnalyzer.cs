using System.Collections.Immutable;
using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Majal.EntityFrameworkCore.Analyzers;

/// <summary>
/// Reports cross-module queries against another module's <c>DbSet&lt;TEntity&gt;</c> property or
/// <c>DbContext.Set&lt;TEntity&gt;()</c> method when the calling module does not declare a dependency on the entity's
/// owning module (MJ025).
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ModuleDbSetAccessAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "MJ025";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: "Forbidden cross-module DbSet access",
        messageFormat: "Module '{0}' cannot query DbSet<{1}> owned by module '{2}'; depend on '{2}' or expose a port instead",
        category: "Design",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterCompilationStartAction(start =>
        {
            var graph = ModuleGraph.Create(start.Compilation);
            if (graph.Modules.IsEmpty) return;

            var dbSetType = start.Compilation.GetTypeByMetadataName("Microsoft.EntityFrameworkCore.DbSet`1");
            var dbContextType = start.Compilation.GetTypeByMetadataName("Microsoft.EntityFrameworkCore.DbContext");
            if (dbSetType is null || dbContextType is null) return;

            var assembly = start.Compilation.Assembly;

            start.RegisterOperationAction(opContext =>
            {
                var propRef = (IPropertyReferenceOperation)opContext.Operation;
                if (propRef.Property.Type is not INamedTypeSymbol { IsGenericType: true } type ||
                    !SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, dbSetType))
                {
                    return;
                }

                if (type.TypeArguments[0] is not INamedTypeSymbol entityType) return;
                CheckAccess(opContext, graph, assembly, entityType, propRef.Syntax.GetLocation());
            }, OperationKind.PropertyReference);

            start.RegisterOperationAction(opContext =>
            {
                var invocation = (IInvocationOperation)opContext.Operation;
                var method = invocation.TargetMethod;
                if (method.Name != "Set" || !method.IsGenericMethod || method.TypeArguments.Length != 1) return;
                if (!InheritsOrEquals(method.ContainingType, dbContextType)) return;
                if (method.TypeArguments[0] is not INamedTypeSymbol entityType) return;

                CheckAccess(opContext, graph, assembly, entityType, invocation.Syntax.GetLocation());
            }, OperationKind.Invocation);
        });
    }

    private static void CheckAccess(
        OperationAnalysisContext context,
        ModuleGraph graph,
        IAssemblySymbol currentAssembly,
        INamedTypeSymbol entityType,
        Location location)
    {
        if (!SymbolEqualityComparer.Default.Equals(entityType.ContainingAssembly, currentAssembly)) return;

        var callerNs = context.ContainingSymbol.ContainingNamespace;
        if (callerNs is null || callerNs.IsGlobalNamespace) return;

        var entityNs = entityType.ContainingNamespace;
        if (entityNs is null || entityNs.IsGlobalNamespace) return;

        var callerModule = graph.FindModuleForNamespace(callerNs.ToDisplayString());
        if (callerModule is null) return;

        var entityModule = graph.FindModuleForNamespace(entityNs.ToDisplayString());
        if (entityModule is null || ReferenceEquals(callerModule, entityModule)) return;

        if (!graph.CanDependOn(callerModule, entityModule))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Rule,
                location,
                callerModule.Name,
                entityType.Name,
                entityModule.Name));
        }
    }

    private static bool InheritsOrEquals(INamedTypeSymbol? type, INamedTypeSymbol baseType)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, baseType)) return true;
        }

        return false;
    }
}
