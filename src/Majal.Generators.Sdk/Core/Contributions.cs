using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Majal.Generators.Sdk;

/// <summary>Something that a package adds to the module of a namespace.</summary>
/// <param name="Namespace">Where it is declared, which says whose it is.</param>
/// <param name="Name">What the user calls it, for the error when it is in no module.</param>
/// <param name="Call">
/// What is called on the <c>visitor</c>, like <c>visitor.Endpoint&lt;global::Shop.Cities.Slice&gt;();</c>. It can be anything that
/// <c>IModuleVisitor</c> has.
/// </param>
public sealed record Contribution(string Namespace, string Name, string Call, LocationInfo? Location)
{
    public static Contribution Of(INamedTypeSymbol symbol, string call) => new(
        symbol.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : "", symbol.Name, call, LocationInfo.From(symbol));
}

public static class Contributions
{
    /// <summary>
    /// Adds each contribution to the module that owns its namespace. The module needs no hint of it: an application that adds
    /// the module gets them too.
    /// </summary>
    /// <param name="name">What the package is called, as a part of an identifier; two packages must not have the same.</param>
    public static void Contribute(this IncrementalGeneratorInitializationContext context, string name, IncrementalValuesProvider<Contribution> contributions)
    {
        var modules = context.Read("Majal.ModuleAttribute", ModuleModel.Extract).Select((t, _) => t.Model).Where(m => m is not null).Select((m, _) => m!.Shape).Collect();
        // Compared by value, so an edit elsewhere writes nothing again.
        var input = contributions.Collect().Combine(modules)
            .Select((all, _) => (Items: new EquatableList<Contribution>(all.Left), Modules: new EquatableList<TypeShape>(all.Right)));

        context.RegisterSourceOutput(input, (output, all) =>
        {
            foreach (var owned in all.Items.ToLookup(item => ModuleNamespaces.OwnerOf(item.Namespace, all.Modules.Select(m => m.Namespace))))
            {
                if (owned.Key is null)
                {
                    foreach (var item in owned) output.ReportDiagnostic(Diagnostic.Create(MajalDiagnostics.OutsideModule, item.Location?.ToLocation(), item.Name));
                    continue;
                }

                var module = all.Modules.First(m => m.Namespace == owned.Key);
                output.AddSource($"{module.HintName}.{name}.g.cs", SourceText.From(new Template(module, name, owned).TransformText(), Encoding.UTF8));
            }
        });
    }

    private sealed class Template(TypeShape module, string name, IEnumerable<Contribution> items) : SourceTemplate
    {
        public override string TransformText()
        {
            using (OpenPartialType(module, attributes: [$"global::Majal.Contributes<{module.FullyQualifiedName}.{name}Contribution>"]))
            {
                WriteLine("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
                using (Block($"public sealed class {name}Contribution : global::Majal.IContribution"))
                using (Block("public static void Describe(global::Majal.IModuleVisitor visitor)"))
                {
                    foreach (var call in items.Select(i => i.Call).Distinct().OrderBy(c => c, StringComparer.Ordinal)) WriteLine(call);
                }
            }

            return ToString();
        }
    }
}
