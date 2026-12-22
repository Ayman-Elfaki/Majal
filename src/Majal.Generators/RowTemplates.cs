using Majal.Common.Abstractions;

namespace Majal.Generators;

/// <summary>What aggregates and entities have in common: how their data move to and from a row.</summary>
internal abstract class StoredTemplate : BaseTemplate
{
    protected const string Accessor = "[global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.";

    /// <summary>The type of a column in the row. Lists are EF Core's own kind there, except inside a JSON column.</summary>
    public static string TypeOf(ColumnModel column) => column.Type switch
    {
        { HoldsEntities: true } type => $"global::System.Collections.Generic.List<{type.Element!.RowName}>",
        { IsList: true, IsDeep: false } type => $"global::System.Collections.Generic.List<{type.Element!.NullableName}>" + (column.IsNullable ? "?" : ""),
        var type => type.Name + (column.IsNullable ? "?" : ""),
    };

    protected void DescribeColumns(IReadOnlyList<ColumnModel> columns, TypeFacts id)
    {
        foreach (var deep in columns.Where(c => c.Type.IsDeep).Select(c => c.Type.Name).Distinct()) WriteLine($"shape.Json<{deep}>();");
        var plain = columns.Where(c => c.Type is { IsDeep: false, HoldsEntities: false }).ToList();
        foreach (var type in plain.SelectMany(c => c.Type.Flatten()).Append(id).Select(t => t with { IsNullable = false }).Distinct())
        {
            if (type.Kind == ValueKind.ValueObject) WriteLine($"shape.ValueObject<{type.Name}, {type.Primitive}>();");
            if (type.Kind == ValueKind.Composite) WriteLine($"shape.Composite<{type.Name}>();");
        }

        foreach (var column in plain.Where(c => c.Type is { IsList: true, Element.Kind: ValueKind.Composite }))
            WriteLine($"shape.CompositeList<{column.Type.Element!.Name}>({Names.Literal(column.Name)});");
        foreach (var column in plain.Where(c => c.Type is { IsList: true, Element.Kind: ValueKind.ValueObject }))
            WriteLine($"shape.ValueObjectList<{column.Type.Element!.Name}, {column.Type.Element.Primitive}>({Names.Literal(column.Name)});");
        foreach (var column in columns.Where(c => c.Type.HoldsEntities))
            WriteLine($"shape.Entities<{EntityArguments(column.Type)}>({Names.Literal(column.Name)}, isLoaded: {(column.Type.Kind == ValueKind.EntityList ? "true" : "false")});");
    }

    protected static string EntityArguments(TypeFacts list) => $"{list.Element!.Name}, {list.Element.Id!.Name}, {list.Element.RowName}";

    protected static string ToRow(ColumnModel column, string value, bool isNullable) =>
        !column.Type.IsList || column.Type.IsDeep ? value
        : isNullable ? $"{value} is {{ }} v{column.Name} ? [.. v{column.Name}] : null"
        : $"[.. {value}]";

    /// <param name="column">The column, which can be nullable when the property is not: another state does without it.</param>
    protected static string FromRow(MemberFacts property, ColumnModel column)
    {
        var value = $"row.{Names.Member(property.Name)}";
        var missing = $"throw Corrupt({Names.Literal($"it has no {Names.Camel(property.Name)}.")})";
        var type = property.Type;
        if (type.Kind == ValueKind.AppendOnly) return $"{type.Name}.None";
        if (type.Kind == ValueKind.EntityList) return $"global::Majal.EntityRows.Read<{EntityArguments(type)}>({value})";
        if (type is { IsList: true, IsDeep: false })
        {
            var items = "items" + property.Name;
            var wrap = type.Kind == ValueKind.ValueList
                ? $"global::Majal.ValueList.From({items})"
                : $"global::Majal.NonEmptyList<{type.Element!.NullableName}>.TryFrom({items}) ?? {missing}";
            return $"{value} is {{ }} {items} ? {wrap} : {(type.IsNullable ? "null" : missing)}";
        }

        return column.IsNullable && !type.IsNullable ? $"{value} ?? {missing}" : value;
    }

    /// <summary>The setters of the row, which only the type they are written into can call.</summary>
    protected void WriteAccessors(string name, string row, string id, IEnumerable<(string Name, string Type)> own, IEnumerable<ColumnModel> columns)
    {
        WriteLine("/// <summary>The only way to write a row: its members are private.</summary>");
        using (Block($"private static class {name}"))
        {
            WriteLine(Accessor + "Constructor)]");
            WriteLine($"public static extern {row} New();");
            foreach (var (property, type) in own.Prepend(("Id", id)).Concat(columns.Where(c => !c.Type.HoldsEntities).Select(c => (c.Name, TypeOf(c)))))
            {
                WriteLine("");
                WriteLine($"{Accessor}Method, Name = \"set_{property}\")]");
                WriteLine($"public static extern void Set{property}({row} row, {type} value);");
            }
        }
    }
}

/// <summary>The class EF Core stores.</summary>
internal abstract class RowTemplate(TypeShape shape, string accessibility) : StoredTemplate
{
    protected string RowName { get; } = shape.Name + "Row";

    protected string Accessibility { get; } = accessibility;

    protected void WriteRow(string summary, string interfaces, string id, IEnumerable<(string Name, string Type)> own, IEnumerable<ColumnModel> columns)
    {
        WriteFileHeader();
        if (shape.Namespace is { } ns)
        {
            WriteLine($"namespace {ns};");
            WriteLine("");
        }

        WriteLine($"/// <summary>{summary}</summary>");
        using (Block($"{Accessibility} sealed class {RowName} : {interfaces}"))
        {
            WriteLine($"private {RowName}()");
            WriteLine("{");
            WriteLine("}");
            Property("Id", id, "");
            foreach (var (name, type) in own) Property(name, type, type == "string" ? " = null!;" : "");
            foreach (var column in columns)
            {
                if (column.Type.Kind == ValueKind.AppendOnly)
                {
                    WriteLine("");
                    WriteLine("/// <summary>The whole history in a query; it is never loaded with the row.</summary>");
                    WriteLine($"public {TypeOf(column)} {Names.Member(column.Name)} {{ get; private set; }} = [];");
                    continue;
                }

                Property(column.Name, TypeOf(column),
                    column.Type.HoldsEntities ? " = [];" : column.IsNullable || (column.Type.IsValueType && !column.Type.IsList) ? "" : " = null!;");
            }
        }
    }

    private void Property(string name, string type, string initial)
    {
        WriteLine("");
        WriteLine($"public {type} {Names.Member(name)} {{ get; private set; }}{initial}");
    }
}

internal sealed class AggregateRowTemplate(AggregateModel model) : RowTemplate(model.Shape, model.Accessibility)
{
    public override string TransformText()
    {
        List<(string, string)> own = [("State", "string"), ("Version", "long")];
        if (model.HasDeadline) own.Add(("Deadline", "global::System.DateTimeOffset?"));
        if (model.IsAudited)
        {
            const string moment = "global::System.DateTimeOffset";
            own.AddRange([("CreatedAt", moment), ("CreatedBy", "string?"), ("UpdatedAt", moment), ("UpdatedBy", "string?")]);
        }

        WriteRow($"How a <see cref=\"{model.Shape.Name}\"/> is stored, in any state. Query it for lists and reports; only the aggregate writes it.",
            model.IsAudited ? "global::Majal.IAuditedRow" : "global::Majal.IRow", model.Id.Name, own, model.Columns());
        if (model.HasStates) WriteQueries();
        return ToString();
    }

    private void WriteQueries()
    {
        WriteLine("");
        using (Block($"{Accessibility} static class {RowName}Queries"))
        {
            WriteLine($"/// <summary>The rows whose {model.Name} is in the state <typeparamref name=\"TState\"/>.</summary>");
            WriteLine($"public static global::System.Linq.IQueryable<{RowName}> InState<TState>(this global::System.Linq.IQueryable<{RowName}> rows)");
            PushIndent();
            WriteLine($"where TState : {model.Shape.FullyQualifiedName}");
            PopIndent();
            WriteLine("{");
            PushIndent();
            foreach (var state in model.States)
            {
                var rows = state.IsHidden ? "global::Majal.RowQueries.IncludeHidden(rows)" : "rows";
                WriteLine($"if (typeof(TState) == typeof({state.FullName})) return global::System.Linq.Queryable.Where({rows}, row => row.State == {Names.Literal(state.StoredName)});");
            }

            WriteLine("return rows;");
            PopIndent();
            WriteLine("}");
        }
    }
}

internal sealed class EntityRowTemplate(EntityModel model) : RowTemplate(model.Shape, model.Accessibility)
{
    public override string TransformText()
    {
        WriteRow($"How a <see cref=\"{model.Shape.Name}\"/> is stored, below the row of its aggregate.",
            $"global::Majal.IEntityRow<{model.Id.Name}>", model.Id.Name, [("Position", "long")], model.Columns());
        return ToString();
    }
}
