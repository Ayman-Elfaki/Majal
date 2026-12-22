using System.Collections.Immutable;
using System.Text;
using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majal.Generators;

/// <summary>Generates what each <c>[Module]</c> contains: the aggregates and features of its namespace.</summary>
[Generator]
public sealed class ModuleGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // Invalid targets are reported by their own generator; here they are only left out.
        var aggregates = AggregatesOf(context.Read("Majal.AggregateAttribute", AggregateModel.ExtractPlain))
            .Combine(AggregatesOf(context.Read("Majal.WorkflowAttribute", AggregateModel.Extract)))
            .Combine(context.Read("Majal.WorkflowAttribute", WorkflowModel.Extract)
                .SelectMany((t, _) => t.Model is { } m ? m.Calls.Select(call => (ModuleItem?)new ModuleItem(m.Shape.Namespace ?? "", call)) : []).Collect())
            .Select((all, _) => ImmutableArray.CreateRange(all.Left.Left.Concat(all.Left.Right).Concat(all.Right)));
        var features = context.Read("Majal.FeatureAttribute", FeatureModel.Extract).Select((t, _) => t.Model is { } m
            ? new ModuleItem(m.Shape.Namespace ?? "", m.Trigger switch
            {
                TriggerKind.On => $"visitor.Subscriber<{m.Shape.FullyQualifiedName}.Slice, {m.InputType}>();",
                TriggerKind.Job => $"visitor.Job<{m.Shape.FullyQualifiedName}.Slice, {m.InputType}>();",
                TriggerKind.Reacts => $"visitor.Reaction<{m.Shape.FullyQualifiedName}.Slice, {m.InputType}>();",
                _ => $"visitor.Endpoint<{m.Shape.FullyQualifiedName}.Slice>();",
            })
            : null).Collect();
        var repositories = context.Read("Majal.RepositoryAttribute`1", RepositoryModel.Extract).Select((t, _) => t.Model is { } m
            ? new ModuleItem(m.Shape.Namespace ?? "", $"visitor.Repository<{m.Shape.FullyQualifiedName}, {m.Shape.FullyQualifiedName}.{RepositoryTemplate.Implementation}>();")
            : null).Collect();
        var modules = context.Read("Majal.ModuleAttribute", ModuleModel.Extract);
        var names = modules.Select((t, _) => t.Model?.Shape.Namespace).Collect().Select((n, _) => new EquatableList<string?>(n));
        var items = aggregates.Combine(features).Combine(repositories)
            .Combine(ServicesOf(context, "Majal.ServiceAttribute")).Combine(ServicesOf(context, "Majal.DomainServiceAttribute")).Combine(ServicesOf(context, "Majal.AdapterAttribute`1"))
            .Select((all, _) => new EquatableList<ModuleItem?>([.. all.Left.Left.Left.Left.Left, .. all.Left.Left.Left.Left.Right, .. all.Left.Left.Left.Right, .. all.Left.Left.Right, .. all.Left.Right, .. all.Right]));

        context.RegisterSourceOutput(modules.Combine(names).Combine(items), (output, input) =>
        {
            var ((target, namespaces), all) = input;
            foreach (var diagnostic in target.Diagnostics) output.ReportDiagnostic(diagnostic.ToDiagnostic());
            if (target.Model is not { } module) return;
            var own = all.Where(i => i is not null && ModuleNamespaces.OwnerOf(i.Namespace, namespaces) == module.Shape.Namespace).Select(i => i!.Call).Distinct();
            output.AddSource($"{module.Shape.HintName}.Module.g.cs",
                SourceText.From(new ModuleTemplate(module, own.OrderBy(c => c, StringComparer.Ordinal)).TransformText(), Encoding.UTF8));
        });
    }

    private static IncrementalValueProvider<ImmutableArray<ModuleItem?>> AggregatesOf(IncrementalValuesProvider<Extracted<AggregateModel>> targets) => targets.Select((t, _) => t.Model is { } m
        ? new ModuleItem(m.Shape.Namespace ?? "", $"visitor.Aggregate<{m.Shape.FullyQualifiedName}, {m.Id.Name}, {m.FullRowName}>();")
        : null).Collect();

    /// <summary>A class marked twice, as with two adapters, is read under each mark; its repeated calls are dropped later.</summary>
    private static IncrementalValueProvider<ImmutableArray<ModuleItem?>> ServicesOf(IncrementalGeneratorInitializationContext context, string attribute)
    {
        var services = context.SyntaxProvider.ForAttributeWithMetadataName(attribute, static (node, _) => node is TypeDeclarationSyntax, static (target, ct) =>
        {
            var diagnostics = new Diagnostics();
            var model = ServiceModel.Extract((INamedTypeSymbol)target.TargetSymbol, diagnostics, ct);
            return new Extracted<ServiceModel>(model, diagnostics.ToList());
        });
        context.RegisterSourceOutput(services, static (output, target) =>
        {
            foreach (var diagnostic in target.Diagnostics) output.ReportDiagnostic(diagnostic.ToDiagnostic());
        });
        return services.SelectMany((t, _) => t.Model is { } m ? m.Calls.Select(call => (ModuleItem?)new ModuleItem(m.Namespace ?? "", call)) : []).Collect();
    }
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
