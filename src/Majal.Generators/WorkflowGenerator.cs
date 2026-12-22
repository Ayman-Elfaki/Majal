using System.Text;
using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Majal.Generators;

/// <summary>Generates what drives a <c>[Workflow]</c>: a slice for each event it follows, and one that wakes it.</summary>
[Generator]
public sealed class WorkflowGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        context.RegisterSourceOutput(context.Read("Majal.WorkflowAttribute", WorkflowModel.Extract), (output, target) =>
        {
            // The generator of its aggregate says that it must be partial.
            foreach (var diagnostic in target.Diagnostics.Where(d => d.Descriptor.Id != MajalDiagnostics.NotPartial.Id)) output.ReportDiagnostic(diagnostic.ToDiagnostic());
            if (target.Model is { } model) output.AddSource($"{model.Shape.HintName}.Steps.g.cs", SourceText.From(new WorkflowTemplate(model).TransformText(), Encoding.UTF8));
        });
}

internal sealed class WorkflowTemplate(WorkflowModel model) : BaseTemplate
{
    private const string Jobs = "global::Majal.IJobs jobs, global::System.TimeProvider clock";

    private readonly string _self = model.Shape.FullyQualifiedName;
    private readonly string _decision = $"global::Majal.Decision<{model.Shape.FullyQualifiedName}>";

    public override string TransformText()
    {
        using (OpenPartialType(model.Shape))
        {
            // A state answers through an override, since only its own code can call its private steps.
            foreach (var step in model.Events)
            {
                var answer = step.AnswerOf(null);
                var otherwise = answer is null && step.Start is not null ? $"global::Majal.SliceContext.Exists({Names.Literal(Names.Snake(model.Shape.Name))})" : "null";
                WriteAnswer(step, "virtual", answer?.Step, otherwise);
            }

            if (model.Timeouts.Count > 0)
            {
                WriteLine($"private protected virtual {_decision} AnswerTimeout({Jobs}) => throw new global::System.InvalidOperationException(\"This state has no timeout.\");");
                WriteLine("");
            }

            foreach (var state in model.States) WriteState(state);
            foreach (var step in model.Events) WriteSlice(step);
            if (model.Timeouts.Count > 0) WriteTimeoutSlice();
        }

        return ToString();
    }

    private void WriteState(string state)
    {
        var answers = model.Events.Select(e => (Event: e, Answer: e.AnswerOf(state))).Where(e => e.Answer is not null).ToList();
        var timeout = model.Timeouts.FirstOrDefault(t => t.State == state);
        if (answers.Count == 0 && timeout is null) return;
        using (Block($"partial record {state}"))
        {
            foreach (var (step, answer) in answers) WriteAnswer(step, "override", answer!.Step, "null");
            if (timeout is not null)
            {
                WriteLine($"private protected override {_decision} AnswerTimeout({Jobs}) => Any({Call(timeout.Step)});");
                WriteLine("");
            }
        }

        WriteLine("");
    }

    private void WriteAnswer(WorkflowEventModel step, string modifier, StepModel? method, string otherwise)
    {
        WriteLine($"private protected {modifier} {_decision}? Answer_{step.Name}({step.Type} domainEvent, {Jobs}) => {(method is null ? otherwise : Decide(method))};");
        WriteLine("");
    }

    /// <summary>A step may have nothing to decide, and it may name the state that it ends in.</summary>
    private string Decide(StepModel step) =>
        step.IsOptional ? $"{Call(step)} is var decision && decision.HasValue ? Any(decision.Value) : default({_decision}?)" : $"Any({Call(step)})";

    private static string Call(StepModel step) => $"{step.Method}({string.Join(", ", step.Arguments.Select(a => a switch
    {
        StepArgument.Event => "domainEvent",
        StepArgument.Jobs => "jobs",
        _ => "clock",
    }))})";

    private void WriteSlice(WorkflowEventModel step)
    {
        var start = step.Start is null ? "null" : $"(jobs, clock) => {Decide(step.Start)}";
        WriteLine("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
        using (Block($"internal sealed class {WorkflowModel.SliceOf(step)} : global::Majal.{(step.IsReaction ? "Reaction" : "Subscriber")}Slice<{step.Type}>"))
        {
            WriteLines($$"""
                public override string Name => {{Names.Literal($"{model.Shape.Name}.{step.Name}")}};

                protected override global::System.Threading.Tasks.Task<global::Majal.SliceResult> HandleAsync({{step.Type}} domainEvent, global::Majal.SliceContext context, global::System.Threading.CancellationToken cancellationToken) =>
                    global::Majal.WorkflowSteps.AnswerAsync<{{_self}}, {{model.Id}}>(context, Name, domainEvent.{{Names.Member(step.IdMember)}},
                        (workflow, jobs, clock) => workflow.Answer_{{step.Name}}(domainEvent, jobs, clock), {{start}}, cancellationToken);
                """);
        }

        WriteLine("");
    }

    private void WriteTimeoutSlice()
    {
        WriteLine("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
        using (Block($"internal sealed class {WorkflowModel.TimeoutSlice} : global::Majal.WorkflowTimeoutSlice<{_self}, {model.Id}, {model.RowName}>"))
        {
            // In small letters, as no event is named like that.
            WriteLines($$"""
                public override string Name => {{Names.Literal($"{model.Shape.Name}.timeout")}};

                protected override {{_decision}} TimeOut({{_self}} workflow, {{Jobs}}) => workflow.AnswerTimeout(jobs, clock);
                """);
        }
    }
}
