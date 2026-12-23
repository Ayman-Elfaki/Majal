using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Majal;

/// <summary>A single validated value. Implemented by the generator for <c>[Id]</c> and <c>[ValueObject&lt;T&gt;]</c> types.</summary>
public interface IValueObject<TSelf, TValue>
    where TSelf : IValueObject<TSelf, TValue>
    where TValue : notnull
{
    TValue Value { get; }

    /// <summary>Normalizes and checks <paramref name="value"/>.</summary>
    static abstract bool TryCreate(TValue? value, [MaybeNullWhen(false)] out TSelf result, [NotNullWhen(false)] out Refused? refusal);

    /// <summary>Wraps a value that was checked when it was stored. Rules tighten over time, and old data must still load.</summary>
    static abstract TSelf Trust(TValue value);
}

/// <summary>A value that breaks the rules of its type was used where only valid ones are expected.</summary>
public sealed class InvalidValueException(string type, Refused refusal) : Exception($"{type}: {refusal.Message}")
{
    public Refused Refusal { get; } = refusal;
}

/// <summary>Writes a value object as its value, and checks it when reading.</summary>
public sealed class ValueObjectJsonConverter<TSelf, TValue> : JsonConverter<TSelf>
    where TSelf : IValueObject<TSelf, TValue>
    where TValue : notnull
{
    public override TSelf? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        TSelf.TryCreate(JsonSerializer.Deserialize<TValue>(ref reader, options), out var result, out var refusal)
            ? result
            : throw new JsonException(refusal.Message);

    public override void Write(Utf8JsonWriter writer, TSelf value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value.Value, options);
}
