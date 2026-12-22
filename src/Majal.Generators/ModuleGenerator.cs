using System.Collections.Immutable;
using System.Text;
using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Majal.Generators;

/// <summary>Generates what each <c>[Module]</c> contains: the aggregates and features of its namespace.</summary>
[Generator]
public sealed class ModuleGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // Invalid targets are reported by their own generator; here they are only left out.
        var aggregates = context.Read("Majal.AggregateAttribute", AggregateModel.Extract).Select((t, _) => t.Model is { } m
            ? new ModuleItem(m.Shape.Namespace ?? "", $"visitor.Aggregate<{m.Shape.FullyQualifiedName}, {m.Id.Name}, {m.FullRowName}>();")
            : null).Collect();
        var features = context.Read("Majal.FeatureAttribute", FeatureModel.Extract).Select((t, _) => t.Model is { } m
            ? new ModuleItem(m.Shape.Namespace ?? "", m.Endpoint is null
                ? $"visitor.Subscriber<{m.Shape.FullyQualifiedName}.Slice, {m.InputType}>();"
                : $"visitor.Endpoint<{m.Shape.FullyQualifiedName}.Slice>();")
            : null).Collect();
        var modules = context.Read("Majal.ModuleAttribute", ModuleModel.Extract);
        var names = modules.Select((t, _) => t.Model?.Shape.Namespace).Collect().Select((n, _) => new EquatableList<string?>(n));
        var items = aggregates.Combine(features).Select((pair, _) => new EquatableList<ModuleItem?>(pair.Left.Concat(pair.Right)));

        context.RegisterSourceOutput(modules.Combine(names).Combine(items), (output, input) =>
        {
            var ((target, namespaces), all) = input;
            foreach (var diagnostic in target.Diagnostics) output.ReportDiagnostic(diagnostic.ToDiagnostic());
            if (target.Model is not { } module) return;
            var own = all.Where(i => i is not null && OwnerOf(i.Namespace, namespaces) == module.Shape.Namespace).Select(i => i!.Call);
            output.AddSource($"{module.Shape.HintName}.Module.g.cs",
                SourceText.From(new ModuleTemplate(module, own.OrderBy(c => c, StringComparer.Ordinal)).TransformText(), Encoding.UTF8));
        });
    }

    /// <summary>The innermost module namespace that <paramref name="ns"/> is in.</summary>
    private static string? OwnerOf(string ns, EquatableList<string?> modules) => modules
        .Where(m => m is not null && (ns == m || ns.StartsWith(m + ".", StringComparison.Ordinal)))
        .OrderByDescending(m => m!.Length).FirstOrDefault();
}

internal sealed class ModuleTemplate(ModuleModel model, IEnumerable<string> items) : BaseTemplate
{
    public override string TransformText()
    {
        using (OpenPartialType(model.Shape, ["global::Majal.IModule"]))
        {
            WriteLine($"public static string Name => {Names.Literal(model.Name)};");
            WriteLine("");
            using (Block("public static void Describe(global::Majal.IModuleVisitor visitor)"))
            {
                foreach (var dependency in model.DependsOn) WriteLine($"visitor.DependsOn<{dependency}>();");
                foreach (var item in items) WriteLine(item);
            }
        }

        return ToString();
    }
}
