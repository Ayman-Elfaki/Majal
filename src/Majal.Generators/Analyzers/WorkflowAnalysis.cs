using Majal.Generators.Sdk;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Generators;

/// <summary>Checks that a workflow neither overlooks an event nor waits forever.</summary>
internal static class WorkflowAnalysis
{
    public static bool IsStep(IMethodSymbol method) =>
        method.HasMajalAttribute("OnAttribute") || method.HasMajalAttribute("ReactsAttribute") || method.HasMajalAttribute("TimeoutAttribute");

    public static bool IsFinal(INamedTypeSymbol state) =>
        state.MajalAttribute("StateAttribute")?.NamedArguments.Any(a => a is { Key: "Final", Value.Value: true }) ?? false;

    public static void Check(SymbolAnalysisContext context, INamedTypeSymbol workflow)
    {
        if (WorkflowModel.Read(workflow) is not { } model) return;
        var states = model.States.Select(name => workflow.GetTypeMembers(name).First()).ToList();
        foreach (var step in model.Events.Where(e => e.NeedsAnswers && e.AnswerOf(null) is null))
        {
            foreach (var state in states.Where(s => step.AnswerOf(s.Name) is null))
                context.Report(MajalDiagnostics.Unanswered, state, workflow.Name, Source.ShortName(step.Type), state.Name);
        }

        foreach (var state in states)
        {
            var goesOn = state.GetMembers().OfType<IMethodSymbol>().Any(m => IsStep(m) || m.HasMajalAttribute("TransitionAttribute"));
            if (goesOn && !IsFinal(state) && !model.Timeouts.Any(t => t.State == state.Name)) context.Report(MajalDiagnostics.WaitsForever, state, workflow.Name, state.Name);
        }

        foreach (var owner in states.Prepend(workflow))
        {
            foreach (var same in WorkflowModel.IgnoredBy(owner).GroupBy(e => e, SymbolEqualityComparer.Default))
            {
                var ignored = same.Key!;
                var name = ignored.Name;
                if (same.Count() > 1) context.Report(MajalDiagnostics.UselessAttribute, owner, $"Ignores<{name}>", owner.Name, "once for an event");
                var answered = owner.GetMembers().OfType<IMethodSymbol>().Where(m => !m.IsStatic).SelectMany(FeatureModel.EventsOf).Any(e => SymbolEqualityComparer.Default.Equals(e.Type, ignored));
                if (answered) context.Report(MajalDiagnostics.UselessAttribute, owner, $"Ignores<{name}>", owner.Name, "for an event that has no step there");
                else if (!model.Events.Any(e => e.Type == ((INamedTypeSymbol)ignored).ToFullyQualifiedName()))
                    context.Report(MajalDiagnostics.UselessAttribute, owner, $"Ignores<{name}>", owner.Name, "for an event that the workflow follows elsewhere");
            }
        }

        // What waits in a queue has to survive it.
        foreach (var method in states.Prepend(workflow).SelectMany(o => o.GetMembers().OfType<IMethodSymbol>()))
        {
            foreach (var (_, input) in method.TypesInMajal("OnAttribute"))
            {
                foreach (var property in Storable.Unqueueable(input))
                    context.Report(MajalDiagnostics.NotQueueable, method, workflow.Name, input.Name, property.Name, property.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
            }
        }
    }
}
