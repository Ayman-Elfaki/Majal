using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;

namespace Majal.Generators;

internal sealed record ValueObjectModel(TypeShape Shape, string Primitive, bool IsId, bool IsText, string? Normalize, EquatableList<string> Rules);

/// <summary>Generates <c>[Id]</c> and <c>[ValueObject&lt;T&gt;]</c> types, which can only be created from a valid value.</summary>
[Generator]
public sealed class ValueObjectGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        foreach (var attribute in new[] { "Majal.IdAttribute", "Majal.ValueObjectAttribute`1" })
        {
            context.Emit(context.Read(attribute, Extract), m => $"{m.Shape.HintName}.Value", m => new ValueObjectTemplate(m).TransformText());
        }
    }

    private static ValueObjectModel? Extract(INamedTypeSymbol symbol, Diagnostics diagnostics, CancellationToken ct)
    {
        var isId = symbol.HasMajalAttribute("IdAttribute");
        if (!symbol.IsRecord || (isId ? !symbol.IsReadOnly : !symbol.IsSealed) || symbol.IsGenericType)
        {
            diagnostics.Add(MajalDiagnostics.ValueShape, symbol, symbol.Name, isId ? "readonly partial record struct" : "sealed partial record");
            return null;
        }

        var methods = symbol.GetMembers().OfType<IMethodSymbol>().Where(m => m.IsStatic).ToList();
        var primitive = TypeFacts.PrimitiveOf(symbol)!;
        return new ValueObjectModel(TypeShape.From(symbol), primitive, isId, primitive == "string",
            methods.FirstOrDefault(m => m.HasMajalAttribute("NormalizeAttribute") && Signatures.IsNormalizer(m, primitive))?.Name,
            new(methods.Where(m => m.HasMajalAttribute("RuleAttribute") && Signatures.IsRule(m, primitive)).Select(m => m.Name)));
    }
}

internal sealed class ValueObjectTemplate(ValueObjectModel model) : BaseTemplate
{
    public override string TransformText()
    {
        var (name, value) = (model.Shape.Name, model.Primitive);
        var rules = model.Rules.Select(r => $"{r}(value)").ToList();
        if (model.IsId) rules.Insert(0, "(value == global::System.Guid.Empty ? new global::Majal.Refused(\"required\", \"An id cannot be empty.\") : null)");
        using (OpenPartialType(model.Shape, [$"global::Majal.IValueObject<{name}, {value}>", $"global::System.IComparable<{name}>"],
                   attributes: [$"global::System.Text.Json.Serialization.JsonConverter(typeof(global::Majal.ValueObjectJsonConverter<{name}, {value}>))"]))
        {
            WriteLines($$"""
                private {{name}}({{value}} value) => Value = value;

                public {{value}} Value { get; }

                """);
            if (model.IsId)
            {
                WriteLines($"""
                    /// <summary>A new id. Ids are ordered by time, so they index well.</summary>
                    public static {name} New() => new(global::System.Guid.CreateVersion7());

                    """);
            }

            WriteLines($$"""
                /// <summary>The value, which must be valid; use <see cref="TryCreate"/> for input.</summary>
                /// <exception cref="global::Majal.InvalidValueException">The value breaks a rule.</exception>
                public static {{name}} Create({{value}} value) =>
                    TryCreate(value, out var result, out var refusal) ? result : throw new global::Majal.InvalidValueException(nameof({{name}}), refusal);

                public static bool TryCreate({{value}}{{(model.IsText ? "?" : "")}} value, [global::System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out {{name}} result, [global::System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out global::Majal.Refused? refusal)
                {
                """);
            PushIndent();
            if (model.IsText)
            {
                WriteLines("""
                    if (value is null)
                    {
                        result = default;
                        refusal = new global::Majal.Refused("required", "A value is required.");
                        return false;
                    }

                    """);
            }

            if (model.Normalize is not null) WriteLine($"value = {model.Normalize}(value);");
            WriteLine($"refusal = {(rules.Count == 0 ? "null" : string.Join(" ?? ", rules))};");
            WriteLine($"result = refusal is null ? new {name}(value) : default;");
            WriteLine("return refusal is null;");
            PopIndent();
            WriteLines($$"""
                }

                static {{name}} global::Majal.IValueObject<{{name}}, {{value}}>.Trust({{value}} value) => new(value);

                public int CompareTo({{name}}{{(model.IsId ? "" : "?")}} other) =>
                    {{(model.IsId ? "" : "other is null ? 1 : ")}}{{(model.IsText ? "string.CompareOrdinal(Value, other.Value)" : $"global::System.Collections.Generic.Comparer<{value}>.Default.Compare(Value, other.Value)")}};

                public override string ToString() => {{(model.IsText ? "Value" : "global::System.FormattableString.Invariant($\"{Value}\")")}};
                """);
        }

        return ToString();
    }
}
