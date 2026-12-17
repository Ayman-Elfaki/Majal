using Majal.Common.Abstractions;
using Majal.Generators.Dtos.Model;

namespace Majal.Generators.Dtos.Binding;

/// <summary>
/// Writes one DTO file. The three directions come from the same plan: <c>FromEntity</c> reads each property with
/// <see cref="Read"/>, <c>Projection</c> reads it the same way but inlines nested DTOs so EF Core can translate it, and
/// <c>ToEntity</c> calls the factory method with the arguments the binder chose.
/// </summary>
internal sealed class DtoWriter : BaseTemplate
{
    private const string Json = "global::System.Text.Json.Serialization";
    private const string Linq = DtoBinder.Linq;

    private readonly DtoNode _root;
    private readonly ReversePlanner _reverse;

    private DtoWriter(DtoNode root, ReversePlanner reverse)
    {
        _root = root;
        _reverse = reverse;
    }

    public static string Write(DtoNode node, ReversePlanner reverse) => new DtoWriter(node, reverse).TransformText();

    public override string TransformText()
    {
        Clear();
        WriteFileHeader();

        var placement = _root.Placement!;
        if (placement.Namespace is not null)
        {
            WriteLine($"namespace {placement.Namespace};");
            WriteLine("");
        }

        var closers = new List<IDisposable>();
        foreach (var container in placement.Containers)
            closers.Add(Block($"partial {container.Keyword} {container.NameWithTypeParameters}"));

        WriteType(_root);

        closers.Reverse();
        foreach (var closer in closers) closer.Dispose();
        return ToString();
    }

    private void WriteType(DtoNode node)
    {
        if (node.Source.Summary is { } summary) WriteLines(summary);

        if (node.IsPolymorphic)
        {
            WriteLine($"[{Json}.JsonPolymorphic(UnknownDerivedTypeHandling = {Json}.JsonUnknownDerivedTypeHandling.FailSerialization)]");
            foreach (var derived in node.DerivedDtos)
                WriteLine($"""[{Json}.JsonDerivedType(typeof({derived.Reference}), typeDiscriminator: "{Camel(derived.Source.Name)}")]""");
        }

        var bases = new List<string>();
        if (node.Base is not null) bases.Add(node.Base.Reference);
        if (node.ExpectsVersion) bases.Add("global::Majal.IExpectedVersion");
        if (node.HasLocale) bases.Add($"global::Majal.ITranslatable<{node.Source.LocaleType}>");
        var baseList = bases.Count == 0 ? "" : " : " + string.Join(", ", bases);

        var modifiers = node.IsPolymorphic ? "abstract partial" : "partial";
        var header = node.Role switch
        {
            DtoRole.Declared => $"{modifiers} {node.Keyword} {node.Self}{baseList}",
            DtoRole.Derived => $"public {modifiers} {node.Keyword} {node.Name}{baseList}",
            _ => $"{node.Accessibility} {modifiers} {node.Keyword} {node.Name}{baseList}"
        };

        using (Block(header))
        {
            var first = true;
            void Gap()
            {
                if (!first) WriteLine("");
                first = false;
            }

            foreach (var property in node.Properties.Where(p => p.Emit))
            {
                if (property.Doc is { } doc) WriteLines(doc);
                if (node.Owner.Settings.RequiredStrings && !property.IsNullable && property.Type == "string")
                    WriteLine($"[{Constants.AnnotationsNamespace}.Required]");
                if (property.MaxLength is { } maxLength)
                    WriteLine($"[{Constants.AnnotationsNamespace}.StringLength({maxLength})]");
                var required = property.IsNullable ? "" : "required ";
                WriteLine($"public {required}{property.Type} {property.Name} {{ get; init; }}");
                first = false;
            }

            if (node.Forward)
            {
                Gap();
                if (node.IsPolymorphic) WritePolymorphicForward(node);
                else WriteForward(node);
            }

            if (_reverse.CanReverse(node))
            {
                Gap();
                if (node.IsPolymorphic) WritePolymorphicReverse(node);
                else WriteReverse(node);
            }

            foreach (var derived in node.DerivedDtos)
            {
                Gap();
                WriteType(derived);
            }
        }
    }

    private void WriteForward(DtoNode node)
    {
        var source = node.Source.TypeName;
        var hides = node.Base is not null ? "new " : "";

        WriteLine($"public static {node.Self} {node.FromName}({source} source) =>");
        PushIndent();
        WriteLine("new()");
        WriteAssignments(node, "source", projection: false, depth: 0);
        WriteLine(";");
        PopIndent();
        WriteLine("");

        WriteLine($"public static {node.Self}? {node.FromName}OrDefault({source}? source) =>");
        PushIndent();
        WriteLine($"source is null ? null : {node.FromName}(source{(node.Source.IsValueType ? ".Value" : "")});");
        PopIndent();
        WriteLine("");

        WriteLine($"public static {hides}global::System.Linq.Expressions.Expression<global::System.Func<{source}, {node.Self}>> Projection =>");
        PushIndent();
        WriteLine($"source => new {node.Self}");
        WriteAssignments(node, "source", projection: true, depth: 0);
        WriteLine(";");
        PopIndent();
    }

    private void WriteAssignments(DtoNode node, string source, bool projection, int depth)
    {
        WriteLine("{");
        PushIndent();
        foreach (var property in node.Properties.Where(p => p.Forward is not null))
            WriteLine($"{property.Name} = {Read(property.Forward!, source, projection, depth, property.IsNullable)},");
        PopIndent();
        Write("}");
    }

    private void WritePolymorphicForward(DtoNode node)
    {
        var source = node.Source.TypeName;

        WriteLine($"public static {node.Self} {node.FromName}({source} source) =>");
        PushIndent();
        WriteLine("source switch");
        WriteLine("{");
        PushIndent();
        foreach (var derived in node.DerivedDtos)
            WriteLine($"{derived.Source.TypeName} derived => {derived.Reference}.{derived.FromName}(derived),");
        WriteLine("_ => throw new global::System.ArgumentOutOfRangeException(nameof(source), source, $\"Unknown derived type '{source.GetType()}'.\")");
        PopIndent();
        WriteLine("};");
        PopIndent();
        WriteLine("");

        WriteLine($"public static {node.Self}? {node.FromName}OrDefault({source}? source) =>");
        PushIndent();
        WriteLine($"source is null ? null : {node.FromName}(source);");
        PopIndent();
        WriteLine("");

        WriteLine($"public static global::System.Linq.Expressions.Expression<global::System.Func<{source}, {node.Self}>> Projection =>");
        PushIndent();
        WriteLine("source =>");
        PushIndent();
        WriteLine(Inline(node, "source", 0) + ";");
        PopIndent();
        PopIndent();
    }

    private void WriteReverse(DtoNode node)
    {
        var source = node.Source;
        var parameters = _reverse.Parameters(node)
            .Select(p => $"{p.ParameterType} {DtoBinder.Escape(p.Name)}");
        var hides = node.Base is not null && _reverse.CanReverse(node.Base) ? "new " : "";

        WriteLine($"public {hides}{source.TypeName} {node.ToName}({string.Join(", ", parameters)}) =>");
        PushIndent();
        WriteLine($"{source.TypeName}.{source.FactoryName}(");
        PushIndent();
        WriteArgumentLines(node.Arguments, a => $"{DtoBinder.Escape(a.Parameter.Name)}: {Argument(a)}");
        PopIndent();
        WriteLine(");");
        PopIndent();
    }

    private void WritePolymorphicReverse(DtoNode node)
    {
        WriteLine($"public {node.Source.TypeName} {node.ToName}() =>");
        PushIndent();
        WriteLine("this switch");
        WriteLine("{");
        PushIndent();
        foreach (var derived in node.DerivedDtos)
            WriteLine($"{derived.Reference} derived => derived.{derived.ToName}(),");
        WriteLine("_ => throw new global::System.InvalidOperationException($\"Unknown derived DTO '{GetType()}'.\")");
        PopIndent();
        WriteLine("};");
        PopIndent();
    }

    private string Argument(ReverseArg argument)
    {
        if (_reverse.IsParameter(argument)) return DtoBinder.Escape(argument.Parameter.Name);
        if (argument.Kind == ArgKind.Expression) return argument.Expression!;

        var child = argument.Child!;
        var shape = argument.Parameter.Shape;
        var access = $"this.{argument.Property}";
        var call = $"{child.ToName}()";

        var forced = argument.IsNullable && !shape.IsNullable;
        if (!shape.IsCollection)
        {
            if (forced)
            {
                var unwrap = child.Keyword.EndsWith("struct", StringComparison.Ordinal) ? ".Value" : "";
                return $"{access}!{unwrap}.{call}";
            }

            return argument.IsNullable ? $"{access} == null ? null : {access}.{call}" : $"{access}.{call}";
        }

        var sourceAccess = forced ? $"{access}!" : access;
        var items = $"{Linq}.Select({sourceAccess}, x => x.{call})";
        var converted = shape.Collection switch
        {
            CollectionKind.Array => $"{Linq}.ToArray({items})",
            CollectionKind.List or CollectionKind.ReadOnlyList => $"{Linq}.ToList({items})",
            CollectionKind.Set => $"{Linq}.ToHashSet({items})",
            _ => items
        };

        return argument.IsNullable && !forced ? $"{access} == null ? null : {converted}" : converted;
    }

    /// <summary>
    /// How a property is read from <paramref name="source"/>. In a projection, nested DTOs are written out as object
    /// initializers, because EF Core can't translate a call to <c>FromEntity</c>.
    /// </summary>
    private string Read(ValueMap map, string source, bool projection, int depth, bool targetIsNullable)
    {
        var access = map.Access.Length == 0 ? source : $"{source}.{map.Access}";

        string Element(string value) => map.Kind switch
        {
            MapKind.Member => $"{value}.{map.Accessor}",
            MapKind.Nested when projection => Inline(map.Dto!, value, depth + 1),
            MapKind.Nested => $"{map.Dto!.Reference}.{map.Dto.FromName}({value})",
            _ => value
        };

        string expression;
        switch (map.Kind)
        {
            case MapKind.Default:
                return "default!";

            case MapKind.Convert:
                return $"{map.Converter}.Convert({access})";

            case MapKind.Direct when map.IsCollection:
                expression = $"{Linq}.ToList({access})";
                break;

            case MapKind.Direct:
                expression = access;
                break;

            case not MapKind.Direct when map.IsCollection:
                var item = $"x{depth}";
                expression = $"{Linq}.ToList({Linq}.Select({access}, {item} => {Element(item)}))";
                break;

            default:
                var value = map.IsNullableValueType ? $"{access}.Value" : access;
                expression = map.IsNullable
                    ? $"{access} == null ? null : ({map.ResultType}?)({Element(value)})"
                    : Element(value);
                return Guarded(map, source, expression, targetIsNullable);
        }

        if (map.IsCollection && map.IsNullable) expression = $"{access} == null ? null : {expression}";
        return Guarded(map, source, expression, targetIsNullable);
    }

    private static string Guarded(ValueMap map, string source, string expression, bool targetIsNullable)
    {
        if (map.Guards is not { Count: > 0 } guards) return expression;
        var condition = string.Join(" || ", guards.Select(g => $"{source}.{g} == null"));
        return targetIsNullable
            ? $"{condition} ? null : ({map.ResultType}?)({expression})"
            : $"{condition} ? default! : ({expression})";
    }

    /// <summary>A nested DTO as an object initializer over <paramref name="source"/>; a polymorphic one as type tests.</summary>
    private string Inline(DtoNode node, string source, int depth)
    {
        if (!node.IsPolymorphic)
        {
            var assignments = node.Properties
                .Where(p => p.Forward is not null)
                .Select(p => $"{p.Name} = {Read(p.Forward!, source, projection: true, depth, p.IsNullable)}");
            return $"new {node.Reference} {{ {string.Join(", ", assignments)} }}";
        }

        var branches = node.DerivedDtos.Select(derived =>
        {
            var cast = $"(({derived.Source.TypeName}){source})";
            return $"{source} is {derived.Source.TypeName} ? ({node.Reference}){Inline(derived, cast, depth)} : ";
        });

        return string.Concat(branches) + "null!";
    }

    private static string Camel(string name) =>
        string.IsNullOrEmpty(name) ? name : char.ToLowerInvariant(name[0]) + name.Substring(1);
}
