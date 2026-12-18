using Majal.Common.Abstractions;

namespace Majal.Generators.ValueObjects;

public sealed class ValueObjectTemplate : BaseTemplate
{
    public ValueObjectGenerator.ValueObjectData Data { get; init; }

    public const string FactoryMethodName = "Create";
    public const string EqualityMethodName = "GetEqualityComponents";

    private string Self => Data.TypeName;

    /// <summary><c>?</c> for classes, whose parameters can be null; nothing for structs.</summary>
    private string Nullable => Data.IsStruct ? "" : "?";

    public override string TransformText()
    {
        Clear();

        List<string> interfaces =
        [
            $"global::System.IEquatable<{Self}>",
            "global::System.IComparable",
            $"global::System.IComparable<{Self}>",
        ];

        List<string> attributes = [];

        if (Data.Value is { } value)
        {
            interfaces.Add($"global::Majal.IValueObject<{value.GenericType}>");
            interfaces.Add($"global::System.IParsable<{Self}>");
            attributes.Add($"global::System.Text.Json.Serialization.JsonConverterAttribute(typeof({Self}.JsonValueObjectConverter))");
            attributes.Add($"global::System.ComponentModel.TypeConverterAttribute(typeof({Self}.ValueObjectTypeConverter))");
        }
        else
        {
            interfaces.Add("global::Majal.IValueObject");
        }

        using (OpenPartialType(Data.Shape, interfaces,
                   $"Provides value-object infrastructure for <see cref=\"{Self.ToCref()}\"/>.", attributes))
        {
            if (Data.Value is { } single) WriteSingleValue(single);
            if (!Data.DeclaresToString) WriteToString();
            WriteEquality();
            WriteOrderingOperators();
        }

        return ToString();
    }

    private void WriteSingleValue(ValueObjectGenerator.ValueData value)
    {
        var type = value.GenericType;

        WriteLines($$"""
            /// <summary>Gets the underlying primitive value encapsulated by this value object.</summary>
            public required {{type}} Value { get; init; }

            """);

        if (!Data.DeclaresCreate)
        {
            WriteLines($$"""
                /// <summary>
                /// Creates a new <see cref="{{Self.ToCref()}}"/> wrapping the specified <paramref name="value"/>.
                /// </summary>
                /// <param name="value">The primitive value to wrap.</param>
                /// <returns>A new <see cref="{{Self.ToCref()}}"/> instance.</returns>
                public static {{Self}} {{FactoryMethodName}}({{type}} value) => new() { Value = value };

                """);
        }

        if (!Data.DeclaresTryCreate)
        {
            WriteLines($$"""
                /// <summary>
                /// Creates a new <see cref="{{Self.ToCref()}}"/> wrapping <paramref name="value"/>, returning a
                /// <see cref="global::Majal.DomainError"/> instead of throwing when validation fails.
                /// </summary>
                public static global::Majal.Outcome<{{Self}}> TryCreate({{type}} value) =>
                    global::Majal.Outcome.Try(() => {{FactoryMethodName}}(value));

                """);
        }

        foreach (var member in value.EnumMembers ?? new EquatableList<string>([]))
        {
            WriteLines($$"""
                /// <summary>
                /// Represents the <see cref="{{type}}.{{member}}"/> value.
                /// </summary>
                public static readonly {{Self}} {{member}} = new() { Value = {{type}}.{{member}} };

                """);
        }

        if (!Data.DeclaresEqualityComponents)
        {
            WriteLines($$"""
                /// <summary>Returns the sequence of components used for structural equality comparisons.</summary>
                private global::System.Collections.Generic.IEnumerable<object?> {{EqualityMethodName}}() { yield return Value; }

                """);
        }

        WriteLines($$"""
            /// <summary>Implicitly converts a <see cref="Value"/> to its underlying primitive type.</summary>
            public static implicit operator {{type}}({{Self}} valueObject) => valueObject.Value;

            /// <summary>Explicitly converts a primitive value to a <see cref="Value"/>.</summary>
            public static explicit operator {{Self}}({{type}} value) => {{FactoryMethodName}}(value);

            /// <inheritdoc />
            public static {{Self}} Parse(string s, global::System.IFormatProvider? provider)
            {
                if (TryParse(s, provider, out var result)) return result;

                var errorMessage = $"'{s}' is not a valid {{Self}}.";
                throw new global::System.FormatException(errorMessage);
            }

            """);

        if (!Data.DeclaresTryParse)
        {
            WriteLine("/// <inheritdoc />");
            using (Block($"public static bool TryParse([global::System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? s, global::System.IFormatProvider? provider, [global::System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out {Self} result)"))
            {
                WriteLines("""
                    result = default;
                    if (string.IsNullOrWhiteSpace(s)) return false;
                    """);

                if (type == "string")
                {
                    WriteLines($$"""
                        result = {{FactoryMethodName}}(s);
                        return true;
                        """);
                }
                else
                {
                    var parse = value.IsEnum
                        ? $"global::System.Enum.TryParse<{type}>(s, true, out var value)" +
                          (value.IsFlagsEnum ? "" : $" && global::System.Enum.IsDefined(typeof({type}), value)")
                        : type is "bool" or "char"
                            ? $"{type}.TryParse(s, out var value)"
                            : $"{type}.TryParse(s, provider, out var value)";

                    WriteLines($$"""
                        if ({{parse}})
                        {
                            result = {{FactoryMethodName}}(value);
                            return true;
                        }
                        return false;
                        """);
                }
            }

            WriteLine("");
        }

        WriteLines($$"""
            /// <inheritdoc />
            public static {{Self}} Parse(string s) =>
                Parse(s, global::System.Globalization.CultureInfo.CurrentCulture);

            /// <inheritdoc />
            public static bool TryParse([global::System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? s, [global::System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out {{Self}} result) =>
                TryParse(s, global::System.Globalization.CultureInfo.CurrentCulture, out result);

            /// <summary>A <see cref="global::System.ComponentModel.TypeConverter"/> that converts string values to this value object and back.</summary>
            public sealed class ValueObjectTypeConverter : global::System.ComponentModel.TypeConverter
            {
                /// <inheritdoc />
                public override bool CanConvertFrom(global::System.ComponentModel.ITypeDescriptorContext? context, global::System.Type sourceType)
                {
                    return sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);
                }

                /// <inheritdoc />
                public override object? ConvertFrom(global::System.ComponentModel.ITypeDescriptorContext? context, global::System.Globalization.CultureInfo? culture, object value)
                {
                    return value is string s ?
                        {{Self}}.Parse(s, culture ?? global::System.Globalization.CultureInfo.CurrentCulture) : base.ConvertFrom(context, culture, value);
                }

                /// <inheritdoc />
                public override bool CanConvertTo(global::System.ComponentModel.ITypeDescriptorContext? context, global::System.Type? destinationType)
                {
                    return destinationType == typeof(string) || base.CanConvertTo(context, destinationType);
                }

                /// <inheritdoc />
                public override object? ConvertTo(global::System.ComponentModel.ITypeDescriptorContext? context, global::System.Globalization.CultureInfo? culture, object? value, global::System.Type destinationType)
                {
                    if (destinationType == typeof(string) && value is {{Self}} vo)
                    {
                        {{(value.IsFormattable
                            ? value.IsValueType
                                ? "return vo.Value.ToString(null, culture ?? global::System.Globalization.CultureInfo.CurrentCulture);"
                                : "return vo.Value?.ToString(null, culture ?? global::System.Globalization.CultureInfo.CurrentCulture) ?? string.Empty;"
                            : "return vo.ToString();")}}
                    }

                    return base.ConvertTo(context, culture, value, destinationType);
                }
            }

            /// <summary>A <see cref="global::System.Text.Json.Serialization.JsonConverter"/> for serializing this value object as JSON.</summary>
            public sealed class JsonValueObjectConverter : global::System.Text.Json.Serialization.JsonConverter<{{Self}}>
            {
                /// <inheritdoc />
                public override {{Self}} Read(ref global::System.Text.Json.Utf8JsonReader reader, global::System.Type typeToConvert, global::System.Text.Json.JsonSerializerOptions options)
                {
                    {{(value.IsNumeric && value.JsonNumberReaderMethod is { } readerMethod
                        ? $"if (reader.TokenType == global::System.Text.Json.JsonTokenType.Number)\n                        return {Self}.{FactoryMethodName}(reader.{readerMethod}());\n\n                    "
                        : "")}}var culture = global::System.Globalization.CultureInfo.InvariantCulture;
                    var value = reader.TokenType == global::System.Text.Json.JsonTokenType.Number
                        ? (reader.TryGetInt64(out var intVal) ? intVal.ToString(culture) : reader.GetDecimal().ToString(culture))
                        : reader.GetString();

                    if ({{Self}}.TryParse(value, culture, out var result))
                        return result;

                    var errorMessage = $"Unable to parse '{value}' as {{Self}}.";
                    throw new global::System.Text.Json.JsonException(errorMessage);
                }

                /// <inheritdoc />
                public override void Write(global::System.Text.Json.Utf8JsonWriter writer, {{Self}} value, global::System.Text.Json.JsonSerializerOptions options)
                {
                    {{(value.IsNumeric
                        ? "writer.WriteNumberValue(value.Value);"
                        : value.GenericType == "string"
                            ? "writer.WriteStringValue(value.Value);"
                            : value.IsEnum
                                ? "writer.WriteStringValue(value.Value.ToString());"
                                : value.IsFormattable
                                    ? value.IsValueType
                                        ? "writer.WriteStringValue(value.Value.ToString(null, global::System.Globalization.CultureInfo.InvariantCulture));"
                                        : "writer.WriteStringValue(value.Value?.ToString(null, global::System.Globalization.CultureInfo.InvariantCulture));"
                                    : value.IsValueType
                                        ? "writer.WriteStringValue(value.Value.ToString());"
                                        : "writer.WriteStringValue(value.Value?.ToString());")}}
                }
            }

            """);
    }

    private void WriteToString()
    {
        if (Data.Properties.Count > 0)
        {
            using (Block("/// <inheritdoc />\npublic override string ToString()"))
            {
                WriteLines("""
                    var sb = new global::System.Text.StringBuilder();
                    sb.Append("{ ");
                    """);

                for (var i = 0; i < Data.Properties.Count; i++)
                {
                    var name = Data.Properties[i].Name;
                    WriteLines($$"""
                        sb.Append("{{name}} = ");
                        if ((object?){{name}} is global::System.Collections.IEnumerable enumerable{{i}} && (object){{name}} is not string)
                        {
                            sb.Append("[");
                            sb.Append(string.Join(", ", global::System.Linq.Enumerable.Cast<object>(enumerable{{i}})));
                            sb.Append("]");
                        }
                        else
                        {
                            sb.Append({{name}});
                        }
                        """);
                    if (i < Data.Properties.Count - 1) WriteLine("sb.Append(\", \");");
                    WriteLine("");
                }

                WriteLines("""
                    sb.Append(" }");
                    return sb.ToString();
                    """);
            }

            WriteLine("");
        }
        else if (Data.Value is { } value)
        {
            if (value.IsEnumerable)
            {
                WriteLines($$"""
                    /// <inheritdoc />
                    public override string ToString()
                    {
                        if (Value is null) return "[]";
                        return "[" + string.Join(", ", global::System.Linq.Enumerable.Cast<object?>(Value)) + "]";
                    }

                    """);
            }
            else if (value.GenericType == "string")
            {
                WriteLines("""
                    /// <inheritdoc />
                    public override string ToString() => Value ?? string.Empty;

                    """);
            }
            else if (value.IsValueType)
            {
                WriteLines("""
                    /// <inheritdoc />
                    public override string ToString() => Value.ToString() ?? string.Empty;

                    """);
            }
            else
            {
                WriteLines("""
                    /// <inheritdoc />
                    public override string ToString() => Value?.ToString() ?? string.Empty;

                    """);
            }
        }
    }

    private void WriteEquality()
    {
        var self = Self;
        var nullable = Nullable;
        var referenceChecks = Data.IsStruct
            ? ""
            : """
              if (other is null) return false;
              if (ReferenceEquals(this, other)) return true;

              """;
        var operatorChecks = Data.IsStruct
            ? ""
            : """
              if (ReferenceEquals(left, right)) return true;
              if (left is null || right is null) return false;

              """;

        if (Data.Value is { } single && !Data.DeclaresEqualityComponents)
        {
            if (!single.IsEnumerable)
            {
                var hashExpr = single.IsValueType
                    ? $"global::System.Collections.Generic.EqualityComparer<{single.GenericType}>.Default.GetHashCode(Value)"
                    : $"Value is null ? 0 : global::System.Collections.Generic.EqualityComparer<{single.GenericType}>.Default.GetHashCode(Value)";

                WriteLines($$"""
                    /// <inheritdoc />
                    public override int GetHashCode() => {{hashExpr}};

                    /// <inheritdoc />
                    public int CompareTo({{self}}{{nullable}} other)
                    {
                    {{Indent(referenceChecks)}}    return global::System.Collections.Generic.Comparer<{{single.GenericType}}>.Default.Compare(Value, other.Value);
                    }

                    /// <inheritdoc />
                    public int CompareTo(object? obj)
                    {
                        if (obj is null) return 1;
                        if (obj is {{self}} other) return this.CompareTo(other);
                        throw new global::System.ArgumentException($"Object must be of type {nameof({{self}})}.", nameof(obj));
                    }

                    /// <inheritdoc />
                    public bool Equals({{self}}{{nullable}} other)
                    {
                    {{Indent(referenceChecks)}}    return global::System.Collections.Generic.EqualityComparer<{{single.GenericType}}>.Default.Equals(Value, other.Value);
                    }

                    """);
            }
            else
            {
                WriteLines($$"""
                    /// <inheritdoc />
                    public override int GetHashCode()
                    {
                        var hashCode = new global::System.HashCode();
                        if (Value is not null)
                        {
                            foreach (var item in Value)
                            {
                                hashCode.Add(item);
                            }
                        }
                        return hashCode.ToHashCode();
                    }

                    /// <inheritdoc />
                    public int CompareTo({{self}}{{nullable}} other)
                    {
                    {{Indent(referenceChecks)}}    return 0;
                    }

                    /// <inheritdoc />
                    public int CompareTo(object? obj)
                    {
                        if (obj is null) return 1;
                        if (obj is {{self}} other) return this.CompareTo(other);
                        throw new global::System.ArgumentException($"Object must be of type {nameof({{self}})}.", nameof(obj));
                    }

                    /// <inheritdoc />
                    public bool Equals({{self}}{{nullable}} other)
                    {
                    {{Indent(referenceChecks)}}    if (Value is null && other.Value is null) return true;
                        if (Value is null || other.Value is null) return false;
                        return global::System.Linq.Enumerable.SequenceEqual(
                            global::System.Linq.Enumerable.Cast<object?>(Value),
                            global::System.Linq.Enumerable.Cast<object?>(other.Value));
                    }

                    """);
            }
        }
        else
        {
            WriteLines($$"""
                /// <inheritdoc />
                public override int GetHashCode()
                {
                    var hashCode = new global::System.HashCode();
                    foreach (var obj in {{EqualityMethodName}}())
                    {
                        if (obj is global::System.Collections.IEnumerable enumerable && obj is not string)
                        {
                            foreach (var item in enumerable)
                            {
                                hashCode.Add(item);
                            }
                        }
                        else
                        {
                            hashCode.Add(obj);
                        }
                    }
                    return hashCode.ToHashCode();
                }

                """);

            WriteComparison();

            WriteLines($$"""
                /// <inheritdoc />
                public bool Equals({{self}}{{nullable}} other)
                {
                {{Indent(referenceChecks)}}    using var thisEnumerator = this.{{EqualityMethodName}}().GetEnumerator();
                    using var otherEnumerator = other.{{EqualityMethodName}}().GetEnumerator();

                    while (true)
                    {
                        var hasThis = thisEnumerator.MoveNext();
                        var hasOther = otherEnumerator.MoveNext();
                        if (!hasThis || !hasOther) return hasThis == hasOther;

                        if (thisEnumerator.Current is global::System.Collections.IEnumerable thisEnumerable &&
                            otherEnumerator.Current is global::System.Collections.IEnumerable otherEnumerable &&
                            thisEnumerator.Current is not string)
                        {
                            if (!global::System.Linq.Enumerable.SequenceEqual(
                                    global::System.Linq.Enumerable.Cast<object?>(thisEnumerable),
                                    global::System.Linq.Enumerable.Cast<object?>(otherEnumerable)))
                                return false;
                        }
                        else if (!object.Equals(thisEnumerator.Current, otherEnumerator.Current))
                        {
                            return false;
                        }
                    }
                }

                """);
        }

        WriteLines($$"""
            /// <inheritdoc />
            public override bool Equals(object? obj)
            {
                return obj is {{self}} other && Equals(other);
            }

            /// <inheritdoc />
            public static bool operator ==({{self}}{{nullable}} left, {{self}}{{nullable}} right)
            {
            {{Indent(operatorChecks)}}    return left.Equals(right);
            }

            /// <inheritdoc />
            public static bool operator !=({{self}}{{nullable}} left, {{self}}{{nullable}} right)
            {
                return !(left == right);
            }

            """);
    }

    private void WriteComparison()
    {
        var self = Self;
        var referenceChecks = Data.IsStruct
            ? ""
            : """
              if (other is null) return 1;
              if (ReferenceEquals(this, other)) return 0;

              """;

        WriteLines($$"""
            /// <inheritdoc />
            public int CompareTo({{self}}{{Nullable}} other)
            {
            {{Indent(referenceChecks)}}    using var thisEnumerator = {{EqualityMethodName}}().GetEnumerator();
                using var otherEnumerator = other.{{EqualityMethodName}}().GetEnumerator();

                while (true)
                {
                    var hasThis = thisEnumerator.MoveNext();
                    var hasOther = otherEnumerator.MoveNext();
                    if (!hasThis || !hasOther) return hasThis.CompareTo(hasOther);

                    if (thisEnumerator.Current is null && otherEnumerator.Current is null) continue;
                    if (thisEnumerator.Current is null) return -1;
                    if (otherEnumerator.Current is null) return 1;

                    if (thisEnumerator.Current is global::System.IComparable comparable)
                    {
                        var result = comparable.CompareTo(otherEnumerator.Current);
                        if (result != 0) return result;
                    }
                }
            }

            /// <inheritdoc />
            public int CompareTo(object? obj)
            {
                if (obj is null) return 1;
                if (obj is {{self}} other) return this.CompareTo(other);
                throw new global::System.ArgumentException($"Object must be of type {nameof({{self}})}.", nameof(obj));
            }

            """);
    }

    private void WriteOrderingOperators()
    {
        var self = Self;
        if (Data.IsStruct)
        {
            WriteLines($$"""
                /// <inheritdoc />
                public static bool operator <({{self}} left, {{self}} right) => left.CompareTo(right) < 0;

                /// <inheritdoc />
                public static bool operator <=({{self}} left, {{self}} right) => left.CompareTo(right) <= 0;

                /// <inheritdoc />
                public static bool operator >({{self}} left, {{self}} right) => left.CompareTo(right) > 0;

                /// <inheritdoc />
                public static bool operator >=({{self}} left, {{self}} right) => left.CompareTo(right) >= 0;
                """);
        }
        else
        {
            WriteLines($$"""
                /// <inheritdoc />
                public static bool operator <({{self}}? left, {{self}}? right) => left is null ? right is not null : left.CompareTo(right) < 0;

                /// <inheritdoc />
                public static bool operator <=({{self}}? left, {{self}}? right) => left is null || left.CompareTo(right) <= 0;

                /// <inheritdoc />
                public static bool operator >({{self}}? left, {{self}}? right) => left is not null && left.CompareTo(right) > 0;

                /// <inheritdoc />
                public static bool operator >=({{self}}? left, {{self}}? right) => left is null ? right is null : left.CompareTo(right) >= 0;
                """);
        }
    }

    /// <summary>Indents each line of an optional block one level, for splicing into a method body.</summary>
    private static string Indent(string block) =>
        block.Length == 0 ? "" : string.Concat(block.Split('\n').Select(l => l.Length == 0 ? "\n" : $"    {l}\n"));
}
