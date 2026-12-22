using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;

namespace Majal.Generators;

/// <summary>Generates the closed half of every <c>[Aggregate]</c>: how states are constructed, and how they are stored.</summary>
[Generator]
public sealed class AggregateGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var targets = context.Read("Majal.AggregateAttribute", AggregateModel.Extract);
        context.Emit(targets, m => $"{m.Shape.HintName}.Aggregate", m => new AggregateTemplate(m).TransformText());
        context.RegisterSourceOutput(targets, (output, target) =>
        {
            if (target.Model is { } model) output.AddSource($"{model.Shape.HintName}.Row.g.cs", new RowTemplate(model).TransformText());
        });
    }
}

internal sealed class AggregateTemplate(AggregateModel model) : BaseTemplate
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
        var checks = model.Invariants.Select(i => $"next.{i}()").Concat(model.HasStates ? ["next.CheckState()"] : []);
        var check = string.Join(" ?? ", checks);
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
    }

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
            var checks = state.Invariants.Count == 0 ? "null" : string.Join(" ?? ", state.Invariants.Select(i => $"{i}()"));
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
                var required = state.Properties.Where(p => !p.Type.IsNullable && _columns.Any(c => c.Name == p.Name && c.IsNullable));
                WriteLine($"shape.State({string.Join(", ", new[] { state.StoredName }.Concat(required.Select(p => p.Name)).Select(Names.Literal))});");
            }

            foreach (var type in _columns.SelectMany(c => c.Type.Flatten()).Append(model.Id).Select(t => t with { IsNullable = false }).Distinct())
            {
                if (type.Kind == ValueKind.ValueObject) WriteLine($"shape.ValueObject<{type.Name}, {type.Primitive}>();");
                if (type.Kind == ValueKind.Composite) WriteLine($"shape.Composite<{type.Name}>();");
            }

            foreach (var column in _columns.Where(c => c.Type is { IsList: true, Element.Kind: ValueKind.Composite }))
                WriteLine($"shape.CompositeList<{column.Type.Element!.Name}>({Names.Literal(column.Name)});");
            foreach (var column in _columns.Where(c => c.Type is { IsList: true, Element.Kind: ValueKind.ValueObject }))
                WriteLine($"shape.ValueObjectList<{column.Type.Element!.Name}, {column.Type.Element.Primitive}>({Names.Literal(column.Name)});");
        }

        WriteLine("");
        WriteLines($"""
            static {_row} {_map}.NewRow() => Row.New();

            static global::Majal.Lineage? {_map}.LineageOf({_self} aggregate) => aggregate._lineage;

            static {_self} {_map}.Continue({_self} aggregate, long version, global::Majal.Lineage lineage) =>
                aggregate with {"{"} Version = version, _lineage = lineage {"}"};

            """);
        WriteWrite();
        WriteLine("");
        WriteRead();
        WriteLine("");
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
            foreach (var column in _columns)
            {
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

    private static string ToRow(ColumnModel column, string value, bool isNullable) =>
        !column.Type.IsList ? value
        : isNullable ? $"{value} is {{ }} v{column.Name} ? [.. v{column.Name}] : null"
        : $"[.. {value}]";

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
                return aggregate with { Version = row.Version, _lineage = lineage };

                global::System.Exception Corrupt(string problem) => new global::Majal.CorruptRowException({{Names.Literal(model.Name)}}, row.Id, problem);
                """);
        }
    }

    private string FromRow(MemberFacts property)
    {
        if (property.Name == "Id") return "row.Id";
        var column = _columns.Single(c => c.Name == property.Name);
        var value = $"row.{Names.Member(property.Name)}";
        var missing = $"throw Corrupt({Names.Literal($"it has no {Names.Camel(property.Name)}.")})";
        var type = property.Type;
        if (type.IsList)
        {
            var wrap = type.Kind == ValueKind.ValueList
                ? "global::Majal.ValueList.From(items)"
                : $"global::Majal.NonEmptyList<{type.Element!.NullableName}>.TryFrom(items) ?? {missing}";
            return $"{value} is {{ }} items{property.Name} ? {wrap.Replace("items", "items" + property.Name)} : {(type.IsNullable ? "null" : missing)}";
        }

        return column.IsNullable && !type.IsNullable ? $"{value} ?? {missing}" : value;
    }

    private void WriteAccessors()
    {
        foreach (var state in model.States)
        {
            WriteLine("[global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Constructor)]");
            WriteLine($"private static extern {state.FullName} New{state.TypeName}({Parameters(model.PropertiesOf(state))});");
            WriteLine("");
        }

        WriteLine("/// <summary>The only way to write a row: its members are private.</summary>");
        using (Block("private static class Row"))
        {
            WriteLine("[global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Constructor)]");
            WriteLine($"public static extern {_row} New();");
            WriteSetter("Id", model.Id.Name);
            WriteSetter("State", "string");
            WriteSetter("Version", "long");
            foreach (var column in _columns) WriteSetter(column.Name, RowTemplate.TypeOf(column));
        }
    }

    private void WriteSetter(string name, string type)
    {
        WriteLine("");
        WriteLine($"[global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Method, Name = \"set_{name}\")]");
        WriteLine($"public static extern void Set{name}({_row} row, {type} value);");
    }

    private static string Parameters(IEnumerable<MemberFacts> properties) =>
        string.Join(", ", properties.Select(p => $"{p.Type.NullableName} {Names.Variable(p.Name)}"));

    private static string Arguments(IEnumerable<MemberFacts> properties) => string.Join(", ", properties.Select(p => Names.Variable(p.Name)));
}

internal sealed class RowTemplate(AggregateModel model) : BaseTemplate
{
    public static string TypeOf(ColumnModel column) =>
        (column.Type.IsList ? $"global::System.Collections.Generic.List<{column.Type.Element!.NullableName}>" : column.Type.Name) + (column.IsNullable ? "?" : "");

    public override string TransformText()
    {
        WriteFileHeader();
        if (model.Shape.Namespace is { } ns)
        {
            WriteLine($"namespace {ns};");
            WriteLine("");
        }

        WriteLine($"/// <summary>How a <see cref=\"{model.Shape.Name}\"/> is stored, in any state. Query it for lists and reports; only the aggregate writes it.</summary>");
        using (Block($"{model.Accessibility} sealed class {model.RowName} : global::Majal.IRow"))
        {
            WriteLine($"private {model.RowName}()");
            WriteLine("{");
            WriteLine("}");
            Property("Id", model.Id.Name, "");
            Property("State", "string", " = null!;");
            Property("Version", "long", "");
            foreach (var column in model.Columns())
                Property(column.Name, TypeOf(column), column.IsNullable || (column.Type.IsValueType && !column.Type.IsList) ? "" : " = null!;");
        }

        if (model.HasStates) WriteQueries();
        return ToString();
    }

    private void WriteQueries()
    {
        WriteLine("");
        using (Block($"{model.Accessibility} static class {model.RowName}Queries"))
        {
            WriteLine($"/// <summary>The rows whose {model.Name} is in the state <typeparamref name=\"TState\"/>.</summary>");
            WriteLine($"public static global::System.Linq.IQueryable<{model.RowName}> InState<TState>(this global::System.Linq.IQueryable<{model.RowName}> rows)");
            PushIndent();
            WriteLine($"where TState : {model.Shape.FullyQualifiedName}");
            PopIndent();
            WriteLine("{");
            PushIndent();
            foreach (var state in model.States)
                WriteLine($"if (typeof(TState) == typeof({state.FullName})) return global::System.Linq.Queryable.Where(rows, row => row.State == {Names.Literal(state.StoredName)});");
            WriteLine("return rows;");
            PopIndent();
            WriteLine("}");
        }
    }

    private void Property(string name, string type, string initial)
    {
        WriteLine("");
        WriteLine($"public {type} {Names.Member(name)} {{ get; private set; }}{initial}");
    }
}
