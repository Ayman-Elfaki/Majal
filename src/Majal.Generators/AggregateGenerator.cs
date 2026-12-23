using Majal.Generators.Sdk;
using Microsoft.CodeAnalysis;

namespace Majal.Generators;

/// <summary>Generates the closed half of every <c>[Aggregate]</c> and <c>[Workflow]</c>: how states are constructed, and how they are stored.</summary>
[Generator]
public sealed class AggregateGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        Emit(context, context.Read("Majal.AggregateAttribute", AggregateModel.ExtractPlain));
        Emit(context, context.Read("Majal.WorkflowAttribute", AggregateModel.Extract));
    }

    private static void Emit(IncrementalGeneratorInitializationContext context, IncrementalValuesProvider<Extracted<AggregateModel>> targets)
    {
        context.Emit(targets, m => $"{m.Shape.HintName}.Aggregate", m => new AggregateTemplate(m).TransformText());
        context.RegisterSourceOutput(targets, (output, target) =>
        {
            if (target.Model is { } model) output.AddSource($"{model.Shape.HintName}.Row.g.cs", new AggregateRowTemplate(model).TransformText());
        });
    }
}

internal sealed class AggregateTemplate(AggregateModel model) : StoredTemplate
{
    private readonly string _self = model.Shape.FullyQualifiedName;
    private readonly string _row = model.FullRowName;
    private readonly string _map = $"global::Majal.IAggregate<{model.Shape.FullyQualifiedName}, {model.Id.Name}, {model.FullRowName}>";
    private readonly List<ColumnModel> _columns = [.. model.Columns()];

    public override string TransformText()
    {
        using (OpenPartialType(model.Shape, [_map]))
        {
            WriteBase();
            WriteStart();
            WriteMap();
            WriteAccessors();
            foreach (var state in model.States)
            {
                if (model.HasStates) WriteState(state);
                else WriteStateMembers(state);
            }
        }

        return ToString();
    }

    private void WriteBase()
    {
        WriteLines("""
            private global::Majal.Lineage? _lineage;

            /// <summary>The version it was loaded or saved at; 0 until it is first saved.</summary>
            public long Version { get; private init; }

            """);
        if (model.HasDeadline)
        {
            WriteLines("""
                /// <summary>When its timeout comes, if it is still in this state by then. Set when it is saved.</summary>
                public global::System.DateTimeOffset? Deadline { get; private init; }

                """);
        }

        if (model.HasStates)
        {
            WriteLines($$"""
                #pragma warning disable CS8618 // The states' constructors set every property.
                private {{model.Shape.Name}}()
                {
                }
                #pragma warning restore CS8618

                private protected abstract global::Majal.Refused? CheckState();

                """);
        }

        var self = model.HasStates ? "virtual " : "";
        if (model.States.Where(s => s.IsHidden).Select(s => s.TypeName).ToList() is { Count: > 0 } hidden)
        {
            WriteLine($"bool global::Majal.IAggregate<{model.Id.Name}>.IsHidden => this is {string.Join(" or ", hidden)};");
            WriteLine("");
        }

        var checks = model.Invariants.Select(i => $"next.{i}()").Concat(ChecksOf(model.Properties, "next.")).Concat(model.HasStates ? ["next.CheckState()"] : []);
        var check = string.Join(" ?? ", checks);
        if (check.Contains(" ?? ")) check = $"({check})";
        // A sealed type cannot be a constraint, and needs none.
        var state = model.HasStates ? "TState" : _self;
        WriteLines($$"""
            /// <summary>Two snapshots are equal when they are the same {{model.Name}} in the same state, whatever their data.</summary>
            public {{self}}bool Equals({{model.Shape.Name}}? other) => other is not null && Id.Equals(other.Id);

            public override int GetHashCode() => Id.GetHashCode();

            private static global::Majal.Refused Refuse(string code, string message) => new(code, message);

            private static global::Majal.Decision<{{state}}> {{(model.HasStates ? "Decide<TState>(TState next)" : $"Decide({_self} next)")}}
                {{(model.HasStates ? $"where TState : {_self} " : "")}}=>
                {{(check.Length == 0 ? "" : $"{check} is {{ }} refusal ? refusal : ")}}new global::Majal.Accepted<{{state}}>(next, []);

            """);
        if (model.HasStates)
        {
            WriteLines($$"""
                /// <summary>Accepts a changed copy that stays in its state, for transitions that every state has.</summary>
                private static global::Majal.Decision<{{_self}}> Stay({{_self}} next) => Decide(next);

                /// <summary>A decision that can end in several states, for a transition that chooses between them.</summary>
                private static global::Majal.Decision<{{_self}}> Any<TState>(global::Majal.Decision<TState> decision)
                    where TState : {{_self}} => decision.Then<{{_self}}>(static state => new global::Majal.Accepted<{{_self}}>(state, []));

                """);
        }
    }

    /// <summary>The invariants of the entities in these properties.</summary>
    private static IEnumerable<string> ChecksOf(IEnumerable<MemberFacts> properties, string owner) =>
        properties.Where(p => p.Type.HoldsEntities).Select(p => $"global::Majal.EntityRows.Check({owner}{Names.Member(p.Name)})");

    private void WriteStart()
    {
        WriteLine($"/// <summary>Starts a new {model.Name}, for its factories.</summary>");
        using (Block("private static class Start"))
        {
            foreach (var state in model.States)
            {
                var properties = model.PropertiesOf(state).ToList();
                WriteLine($"public static global::Majal.Decision<{state.FullName}> {(model.HasStates ? state.TypeName : "New")}({Parameters(properties)}) => Decide(New{state.TypeName}({Arguments(properties)}));");
            }
        }

        WriteLine("");
    }

    private void WriteState(StateModel state)
    {
        WriteLine("");
        using (Block($"partial record {state.TypeName}"))
        {
            WriteStateMembers(state);
            var own = state.Invariants.Select(i => $"{i}()").Concat(ChecksOf(state.Properties, "")).ToList();
            var checks = own.Count == 0 ? "null" : string.Join(" ?? ", own);
            WriteLines($$"""

                public bool Equals({{state.TypeName}}? other) => base.Equals(({{_self}}?)other);

                public override int GetHashCode() => base.GetHashCode();

                private protected override global::Majal.Refused? CheckState() => {{checks}};
                """);
            WriteBecome(state);
        }
    }

    private void WriteStateMembers(StateModel state)
    {
        var properties = model.PropertiesOf(state).ToList();
        using (Block($"private {state.TypeName}({Parameters(properties)})"))
        {
            foreach (var property in properties) WriteLine($"this.{Names.Member(property.Name)} = {Names.Variable(property.Name)};");
        }

        WriteLines($$"""

            /// <summary>Accepts a changed copy that stays in this state.</summary>
            private global::Majal.Decision<{{state.FullName}}> Stay({{state.FullName}} next) => Decide(next);
            """);
    }

    private void WriteBecome(StateModel state)
    {
        var others = model.States.Where(s => s.TypeName != state.TypeName).ToList();
        if (others.Count == 0) return;
        WriteLines("""

            /// <summary>Moves on to another state: it keeps what both have, and asks for what is new.</summary>
            private Becoming Become => new(this);

            """);
        using (Block($"private readonly struct Becoming({state.FullName} from)"))
        {
            var kept = model.PropertiesOf(state).ToDictionary(p => p.Name);
            foreach (var next in others)
            {
                var properties = model.PropertiesOf(next).ToList();
                bool IsKept(MemberFacts p) => kept.TryGetValue(p.Name, out var own) && (own.Type.IsNullable is false || p.Type.IsNullable);
                WriteLines($$"""
                    public global::Majal.Decision<{{next.FullName}}> {{next.TypeName}}({{Parameters(properties.Where(p => !IsKept(p)))}}) =>
                        Decide(New{{next.TypeName}}({{string.Join(", ", properties.Select(p => IsKept(p) ? $"from.{Names.Member(p.Name)}" : Names.Variable(p.Name)))}}) with { Version = from.Version, _lineage = from._lineage });
                    """);
            }
        }
    }

    private void WriteMap()
    {
        WriteLine($"static string {_map}.Name => {Names.Literal(model.Name)};");
        WriteLine("");
        using (Block($"static void {_map}.Describe(global::Majal.IRowShape shape)"))
        {
            foreach (var state in model.States)
            {
                var required = state.Properties.Where(p => !p.Type.IsNullable && _columns.Any(c => c.Name == p.Name && c.IsNullable && !c.Type.HoldsEntities));
                WriteLine($"shape.State({string.Join(", ", new[] { state.StoredName }.Concat(required.Select(p => p.Name)).Select(Names.Literal))});");
            }

            foreach (var state in model.States.Where(s => s.IsHidden)) WriteLine($"shape.Hidden({Names.Literal(state.StoredName)});");
            foreach (var key in model.ScopeKeys) WriteLine($"shape.ScopeKey<{model.Properties.First(p => p.Name == key).Type.Name}>({Names.Literal(key)});");
            foreach (var unique in model.Uniques) WriteLine($"shape.Unique([{string.Join(", ", unique.Properties.Select(Names.Literal))}], [{string.Join(", ", unique.States.Select(Names.Literal))}]);");
            DescribeColumns(_columns, model.Id);
        }

        WriteLine("");
        WriteLines($"""
            static {_row} {_map}.NewRow() => Row.New();

            static global::Majal.Lineage? {_map}.LineageOf({_self} aggregate) => aggregate._lineage;

            static {_self} {_map}.Continue({_self} aggregate, long version, global::Majal.Lineage lineage) =>
                aggregate with {"{"} Version = version, _lineage = lineage{History()} {"}"};

            """);
        WriteWrite();
        WriteLine("");
        if (model.HasDeadline) WriteDeadline();
        WriteRead();
        WriteLine("");
    }

    private void WriteDeadline()
    {
        const string moment = "global::System.DateTimeOffset?";
        var waits = model.States.Where(s => s.Wait is not null).Select(s => s.Wait!.Until is { } until
            ? $"{s.FullName} s => new global::Majal.Wait(null, s.{Names.Member(until)})"
            : $"{s.FullName} => new global::Majal.Wait(new global::System.TimeSpan({s.Wait.Ticks}L), null)");
        WriteLines($$"""
            static bool {{_map}}.HasDeadline => true;

            static global::Majal.Wait? {{_map}}.WaitOf({{_self}} aggregate) =>
                aggregate switch { {{string.Join(", ", waits.Append("_ => (global::Majal.Wait?)null"))}} };

            static {{moment}} {{_map}}.DeadlineOf({{_self}} aggregate) => aggregate.Deadline;

            static {{_self}} {{_map}}.WithDeadline({{_self}} aggregate, {{moment}} deadline) => aggregate with { Deadline = deadline };

            """);
    }

    private void WriteWrite()
    {
        using (Block($"static void {_map}.Write({_self} aggregate, {_row} row, long version)"))
        {
            var stored = model.HasStates
                ? $"aggregate switch {{ {string.Join(", ", model.States.Select(s => $"{s.FullName} => {Names.Literal(s.StoredName)}"))} }}"
                : Names.Literal(model.States[0].StoredName);
            WriteLine("Row.SetId(row, aggregate.Id);");
            WriteLine($"Row.SetState(row, {stored});");
            WriteLine("Row.SetVersion(row, version);");
            if (model.HasDeadline) WriteLine("Row.SetDeadline(row, aggregate.Deadline);");
            foreach (var column in _columns)
            {
                if (column.Type.HoldsEntities)
                {
                    var name = Names.Member(column.Name);
                    var value = column.IsShared ? $"aggregate.{name}"
                        : $"aggregate switch {{ {string.Join(", ", model.States.Where(s => s.Properties.Any(p => p.Name == column.Name)).Select(s => $"{s.FullName} s => s.{name}"))}{(column.IsNullable ? ", _ => null" : "")} }}";
                    WriteLine($"global::Majal.EntityRows.{(column.Type.Kind == ValueKind.EntityList ? "Write" : "Append")}<{EntityArguments(column.Type)}>(row.{name}, {value}{(column.Type.Kind == ValueKind.AppendOnly ? ", version" : "")});");
                    continue;
                }

                if (column.IsShared)
                {
                    WriteLine($"Row.Set{column.Name}(row, {ToRow(column, $"aggregate.{Names.Member(column.Name)}", column.Type.IsNullable)});");
                    continue;
                }

                var arms = model.States.SelectMany(s => s.Properties.Where(p => p.Name == column.Name)
                    .Select(p => $"{s.FullName} s => {ToRow(column, $"s.{Names.Member(p.Name)}", p.Type.IsNullable)}")).ToList();
                if (arms.Count < model.States.Count) arms.Add("_ => null");
                WriteLine($"Row.Set{column.Name}(row, aggregate switch {{ {string.Join(", ", arms)} }});");
            }
        }
    }

    /// <summary>Entries of a history are stored once, so the saved snapshot goes on without them.</summary>
    private string History() => string.Concat(model.Properties.Where(p => p.Type.Kind == ValueKind.AppendOnly).Select(p => $", {Names.Member(p.Name)} = {p.Type.Name}.None"));

    private void WriteRead()
    {
        using (Block($"static {_self} {_map}.Read({_row} row, global::Majal.Lineage lineage)"))
        {
            WriteLine($"{_self} aggregate = row.State switch");
            WriteLine("{");
            PushIndent();
            foreach (var state in model.States)
                WriteLine($"{Names.Literal(state.StoredName)} => New{state.TypeName}({string.Join(", ", model.PropertiesOf(state).Select(FromRow))}),");
            WriteLine("_ => throw Corrupt($\"its state '{row.State}' is unknown.\"),");
            PopIndent();
            WriteLines($$"""
                };
                return aggregate with { Version = row.Version,{{(model.HasDeadline ? " Deadline = row.Deadline," : "")}} _lineage = lineage };

                global::System.Exception Corrupt(string problem) => new global::Majal.CorruptRowException({{Names.Literal(model.Name)}}, row.Id, problem);
                """);
        }
    }

    private string FromRow(MemberFacts property) =>
        property.Name == "Id" ? "row.Id" : FromRow(property, _columns.Single(c => c.Name == property.Name));

    private void WriteAccessors()
    {
        foreach (var state in model.States)
        {
            WriteLine(Accessor + "Constructor)]");
            WriteLine($"private static extern {state.FullName} New{state.TypeName}({Parameters(model.PropertiesOf(state))});");
            WriteLine("");
        }

        WriteAccessors("Row", _row, model.Id.Name, [("State", "string"), ("Version", "long"), .. model.HasDeadline ? [("Deadline", "global::System.DateTimeOffset?")] : Array.Empty<(string, string)>()], _columns);
    }

    private static string Parameters(IEnumerable<MemberFacts> properties) =>
        string.Join(", ", properties.Select(p => $"{p.Type.NullableName} {Names.Variable(p.Name)}"));

    private static string Arguments(IEnumerable<MemberFacts> properties) => string.Join(", ", properties.Select(p => Names.Variable(p.Name)));
}
