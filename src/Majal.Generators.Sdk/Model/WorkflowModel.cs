using Microsoft.CodeAnalysis;

namespace Majal.Generators.Sdk;

/// <summary>What limits a stay in a state: a duration in ticks, or the property with the moment.</summary>
internal sealed record WaitModel(long Ticks, string? Until);

/// <summary>What a step can be given.</summary>
internal enum StepArgument
{
    Event,
    Jobs,
    Clock,
}

/// <summary>A method that decides about an event or a timeout.</summary>
internal sealed record StepModel(string Method, EquatableList<StepArgument> Arguments, bool IsOptional);

/// <summary>What a state says about an event: a step, or that it ignores it.</summary>
/// <param name="State">The state's name; <see langword="null"/> for all states that say nothing themselves.</param>
internal sealed record StateAnswer(string? State, StepModel? Step);

/// <summary>An event that a workflow follows.</summary>
/// <param name="Name">The event's short name, made unique within the workflow.</param>
/// <param name="IsReaction">Whether it is answered before the commit.</param>
/// <param name="IdMember">The event's property with the workflow's id.</param>
internal sealed record WorkflowEventModel(string Name, string Type, bool IsReaction, string IdMember, StepModel? Start, EquatableList<StateAnswer> Answers)
{
    public StateAnswer? AnswerOf(string? state) => Answers.FirstOrDefault(a => a.State == state);

    /// <summary>Whether a workflow that exists has to know the event. One that only starts it does not come again.</summary>
    public bool NeedsAnswers => Start is null || Answers.Any(a => a.Step is not null);
}

internal sealed record StateTimeoutModel(string State, StepModel Step);

/// <summary>What a workflow does besides being an aggregate.</summary>
internal sealed record WorkflowModel(TypeShape Shape, string Id, string RowName, EquatableList<string> States, EquatableList<WorkflowEventModel> Events, EquatableList<StateTimeoutModel> Timeouts)
{
    public const string TimeoutSlice = "TimeoutSlice";

    /// <summary>The calls that tell a module about it.</summary>
    public IEnumerable<string> Calls => Events
        .Select(e => $"visitor.{(e.IsReaction ? "Reaction" : "Subscriber")}<{Shape.FullyQualifiedName}.{SliceOf(e)}, {e.Type}>();")
        .Concat(Timeouts.Count == 0 ? [] : [$"visitor.Job<{Shape.FullyQualifiedName}.{TimeoutSlice}, global::Majal.WorkflowTimeout<{Shape.FullyQualifiedName}, {Id}>>();"]);

    public static string SliceOf(WorkflowEventModel step) => "Step_" + step.Name;

    public static WorkflowModel? Extract(INamedTypeSymbol symbol, Diagnostics diagnostics, CancellationToken ct)
    {
        // The aggregate's own generator says what is wrong with it; without that half there is nothing to add to.
        var ofAggregate = new Diagnostics();
        return AggregateModel.Extract(symbol, ofAggregate, ct) is { } aggregate && !ofAggregate.HasErrors ? Read(symbol, aggregate, diagnostics) : null;
    }

    /// <summary>For analyzers, which see the generated half too and would find its names taken.</summary>
    public static WorkflowModel? Read(INamedTypeSymbol symbol) => AggregateModel.Extract(symbol, new Diagnostics(), default) is { } aggregate ? Read(symbol, aggregate, new Diagnostics()) : null;

    private static WorkflowModel Read(INamedTypeSymbol symbol, AggregateModel aggregate, Diagnostics diagnostics)
    {
        var states = symbol.GetTypeMembers().Where(t => t.HasMajalAttribute("StateAttribute")).ToList();
        var steps = new List<Step>();
        foreach (var owner in states.Prepend(symbol))
        {
            foreach (var method in owner.GetMembers().OfType<IMethodSymbol>())
            {
                foreach (var trigger in FeatureModel.TriggersOf(method))
                {
                    if (StepOf(method, symbol, owner, trigger, diagnostics) is { } step) steps.Add(new Step(owner, method, trigger, step));
                }
            }
        }

        var events = new List<WorkflowEventModel>();
        foreach (var followers in steps.GroupBy(s => s.Event, SymbolEqualityComparer.Default))
        {
            if (EventOf((INamedTypeSymbol)followers.Key!, [.. followers], symbol, states, diagnostics) is { } model) events.Add(model);
        }

        // Two modules can have an event of the same name.
        var names = events.GroupBy(e => e.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        events = [.. events.Select(e => names.Contains(e.Name) ? e with { Name = e.Type.Replace("global::", "").Replace('.', '_') } : e).OrderBy(e => e.Name, StringComparer.Ordinal)];
        return new WorkflowModel(TypeShape.From(symbol), aggregate.Id.Name, aggregate.FullRowName, new(states.Select(s => s.Name)), new(events), new(TimeoutsOf(symbol, states, diagnostics)));
    }

    private static WorkflowEventModel? EventOf(INamedTypeSymbol domainEvent, List<Step> steps, INamedTypeSymbol workflow, List<INamedTypeSymbol> states, Diagnostics diagnostics)
    {
        var symbols = SymbolEqualityComparer.Default;
        if (steps.FirstOrDefault(s => s.IsReaction != steps[0].IsReaction) is { } mixed)
        {
            diagnostics.Add(MajalDiagnostics.MixedTriggers, mixed.Method, workflow.Name, domainEvent.Name);
            return null;
        }

        var repeated = steps.GroupBy(s => (s.Method.IsStatic, s.Owner), (key, group) => group.Skip(1).FirstOrDefault()).FirstOrDefault(s => s is not null);
        if (repeated is not null)
        {
            diagnostics.Add(MajalDiagnostics.RepeatedStep, repeated.Method, repeated.Owner.Name, domainEvent.Name);
            return null;
        }

        var named = steps.Select(s => s.IdMember).Where(n => n is not null).Distinct().ToList();
        var id = workflow.GetMembers("Id").OfType<IPropertySymbol>().First().Type;
        var matches = TypeFacts.StoredOf(domainEvent).Where(p => symbols.Equals(p.Type, id) && (named.Count == 0 || named.Contains(p.Name))).ToList();
        if (matches.Count != 1 || named.Count > 1)
        {
            diagnostics.Add(MajalDiagnostics.Correlation, steps[0].Method, workflow.Name, domainEvent.Name, id.Name);
            return null;
        }

        var answers = new List<StateAnswer>();
        foreach (var owner in states.Prepend(workflow))
        {
            var step = steps.FirstOrDefault(s => !s.Method.IsStatic && symbols.Equals(s.Owner, owner))?.Model;
            if (step is not null || IgnoredBy(owner).Contains(domainEvent, symbols)) answers.Add(new StateAnswer(symbols.Equals(owner, workflow) ? null : owner.Name, step));
        }

        return new WorkflowEventModel(domainEvent.Name, domainEvent.ToFullyQualifiedName(), steps[0].IsReaction, matches[0].Name, steps.FirstOrDefault(s => s.Method.IsStatic)?.Model, new(answers));
    }

    public static IEnumerable<ISymbol> IgnoredBy(INamedTypeSymbol owner) => owner.GetAttributes()
        .Where(a => Signatures.IsMajal(a.AttributeClass, "IgnoresAttribute")).Select(a => a.AttributeClass!.TypeArguments[0]);

    private static List<StateTimeoutModel> TimeoutsOf(INamedTypeSymbol workflow, List<INamedTypeSymbol> states, Diagnostics diagnostics)
    {
        var timeouts = new List<StateTimeoutModel>();
        foreach (var state in states)
        {
            var methods = TimeoutMethodsOf(state).ToList();
            if (methods.Count == 0) continue;
            if (methods.Count > 1) diagnostics.Add(MajalDiagnostics.RepeatedStep, methods[1], state.Name, "Timeout");
            if (ProblemOf(methods[0], state) is { } problem) diagnostics.Add(MajalDiagnostics.BadTimeout, methods[0], $"{state.Name}.{methods[0].Name}", problem);
            if (StepOf(methods[0], workflow, state, null, diagnostics) is { } step) timeouts.Add(new StateTimeoutModel(state.Name, step));
        }

        return timeouts;
    }

    private static IEnumerable<IMethodSymbol> TimeoutMethodsOf(INamedTypeSymbol state) => state.GetMembers().OfType<IMethodSymbol>().Where(m => m.HasMajalAttribute("TimeoutAttribute"));

    /// <summary>The limit of a state, if it has one that makes sense.</summary>
    public static WaitModel? WaitOf(INamedTypeSymbol state) =>
        TimeoutMethodsOf(state).FirstOrDefault() is { } method && ProblemOf(method, state) is null ? new WaitModel(TicksOf(method) ?? 0, UntilOf(method)) : null;

    private static string? UntilOf(IMethodSymbol method) => method.MajalAttribute("TimeoutAttribute")!.ConstructorArguments.FirstOrDefault().Value as string;

    private static long? TicksOf(IMethodSymbol method)
    {
        var parts = method.MajalAttribute("TimeoutAttribute")!.NamedArguments.ToDictionary(a => a.Key, a => a.Value.Value is double value ? value : 0);
        if (parts.Count == 0) return null;
        double Part(string name) => parts.TryGetValue(name, out var value) ? value : 0;
        var seconds = ((Part("Days") * 24 + Part("Hours")) * 60 + Part("Minutes")) * 60 + Part("Seconds");
        // A thousand years are as good as forever, and still leave room to add them to a date.
        return seconds is >= 0.001 and <= 3.2e10 ? (long)(seconds * TimeSpan.TicksPerSecond) : -1;
    }

    private static string? ProblemOf(IMethodSymbol method, INamedTypeSymbol state)
    {
        var (until, ticks) = (UntilOf(method), TicksOf(method));
        if (until is null) return ticks is null ? "say after how long, like [Timeout(Minutes = 30)], or name the property with the moment" : ticks < 0 ? "it takes no time, or more than a thousand years" : null;
        if (ticks is not null) return "it has both a duration and a moment; keep one";
        var property = state.GetMembers(until).Concat(state.BaseType!.GetMembers(until)).OfType<IPropertySymbol>().FirstOrDefault();
        return property is null ? $"neither '{state.Name}' nor its workflow has a property '{until}'"
            : property.Type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString().TrimEnd('?') != "System.DateTimeOffset" ? $"'{until}' is not a 'DateTimeOffset'"
            : null;
    }

    /// <param name="trigger">The attribute with the event; <see langword="null"/> for a timeout.</param>
    private static StepModel? StepOf(IMethodSymbol method, INamedTypeSymbol workflow, INamedTypeSymbol owner, AttributeData? trigger, Diagnostics diagnostics)
    {
        var domainEvent = trigger?.AttributeClass!.TypeArguments[0];
        var arguments = new List<StepArgument>();
        var fits = !method.IsGenericMethod;
        foreach (var parameter in method.Parameters)
        {
            if (parameter.RefKind != RefKind.None) fits = false;
            if (domainEvent is not null && SymbolEqualityComparer.Default.Equals(parameter.Type, domainEvent)) arguments.Add(StepArgument.Event);
            else if (Signatures.IsMajal(parameter.Type, "IJobs")) arguments.Add(StepArgument.Jobs);
            else if (parameter.Type.ToDisplayString() == "System.TimeProvider") arguments.Add(StepArgument.Clock);
            else fits = false;
        }

        var isOptional = method.ReturnType is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T };
        var decided = method.ReturnType.Name is "Task" or "ValueTask" ? null : Signatures.DecidedState(method.ReturnType);
        fits &= SymbolEqualityComparer.Default.Equals(FeatureModel.AggregateOf(decided), workflow);
        fits &= domainEvent is null ? !method.IsStatic && !isOptional : !method.IsStatic || (SymbolEqualityComparer.Default.Equals(owner, workflow) && trigger!.AttributeClass!.Name == "ReactsAttribute");
        if (fits) return new StepModel(method.Name, new(arguments), isOptional);

        diagnostics.Add(MajalDiagnostics.StepShape, method, owner.Name, method.Name, domainEvent switch
        {
            null => $"an instance method of a state that returns a 'Decision' of '{workflow.Name}' or one of its states, and takes nothing but 'IJobs' and 'TimeProvider'",
            _ when method.IsStatic => $"a static method of '{workflow.Name}' itself with [Reacts<{domainEvent.Name}>], so that the workflow starts in the commit of what it is about; it returns a 'Decision' of a state and takes nothing but the event, 'IJobs' and 'TimeProvider'",
            _ => $"a method that returns a 'Decision' of '{workflow.Name}' or one of its states, and takes nothing but the event, 'IJobs' and 'TimeProvider'; let a feature do what takes more",
        });
        return null;
    }

    private sealed record Step(INamedTypeSymbol Owner, IMethodSymbol Method, AttributeData Trigger, StepModel Model)
    {
        public ISymbol Event => Trigger.AttributeClass!.TypeArguments[0];

        public bool IsReaction => Trigger.AttributeClass!.Name == "ReactsAttribute";

        public string? IdMember => Trigger.NamedArguments.FirstOrDefault(a => a.Key == "Id").Value.Value as string;
    }
}
