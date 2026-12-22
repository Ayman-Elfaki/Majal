using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;

namespace Majal.Generators;

/// <summary>Generates how every <c>[Entity]</c> is stored in a table below its aggregate.</summary>
[Generator]
public sealed class EntityGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var targets = context.Read("Majal.EntityAttribute", EntityModel.Extract);
        context.Emit(targets, m => $"{m.Shape.HintName}.Entity", m => new EntityTemplate(m).TransformText());
        context.RegisterSourceOutput(targets, (output, target) =>
        {
            if (target.Model is { } model) output.AddSource($"{model.Shape.HintName}.Row.g.cs", new EntityRowTemplate(model).TransformText());
        });
    }
}

internal sealed class EntityTemplate(EntityModel model) : StoredTemplate
{
    // Unlike an aggregate, an entity may well have a property called Row.
    private const string Writer = "RowAccess";

    public override string TransformText()
    {
        var self = model.Shape.FullyQualifiedName;
        var row = self + "Row";
        var map = $"global::Majal.IEntity<{self}, {model.Id.Name}, {row}>";
        var columns = model.Columns().ToList();
        using (OpenPartialType(model.Shape, [map]))
        {
            WriteLines($$"""
                /// <summary>Two entities are equal when they have the same id, whatever their data.</summary>
                public bool Equals({{model.Shape.Name}}? other) => other is not null && Id.Equals(other.Id);

                public override int GetHashCode() => Id.GetHashCode();

                """);
            if (model.Invariants.Count > 0)
            {
                WriteLine($"global::Majal.Refused? global::Majal.IEntity.Check() => {string.Join(" ?? ", model.Invariants.Select(i => $"{i}()"))};");
                WriteLine("");
            }

            using (Block($"static void {map}.Describe(global::Majal.IRowShape shape)")) DescribeColumns(columns, model.Id);
            WriteLine("");
            WriteLine($"static {row} {map}.NewRow() => {Writer}.New();");
            WriteLine("");
            using (Block($"static void {map}.Write({self} entity, {row} row, long position)"))
            {
                WriteLine($"{Writer}.SetId(row, entity.Id);");
                WriteLine($"{Writer}.SetPosition(row, position);");
                foreach (var column in columns)
                    WriteLine($"{Writer}.Set{column.Name}(row, {ToRow(column, $"entity.{Names.Member(column.Name)}", column.IsNullable)});");
            }

            WriteLine("");
            using (Block($"static {self} {map}.Read({row} row)"))
            {
                var arguments = model.Properties.Select(p => p.Name == "Id" ? "row.Id" : FromRow(p, columns.Single(c => c.Name == p.Name))).ToList();
                WriteLine($"return new {self}({string.Join(", ", arguments)});");
                // Only a list can be missing: the other columns are as optional as their properties.
                if (arguments.Any(a => a.Contains("throw Corrupt(")))
                {
                    WriteLine("");
                    WriteLine($"global::System.Exception Corrupt(string problem) => new global::Majal.CorruptRowException({Names.Literal(Names.Snake(model.Shape.Name))}, row.Id, problem);");
                }
            }

            WriteLine("");
            WriteAccessors(Writer, row, model.Id.Name, [("Position", "long")], columns);
        }

        return ToString();
    }
}
