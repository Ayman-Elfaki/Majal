using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Majal;

/// <summary>
/// Stores a record with records or lists inside as one JSON text, in a column or as waiting work. Reading trusts the values, as with columns: rules tighten
/// over time, and old rows must still load. A field that is missing is an error unless it is optional.
/// </summary>
internal sealed class StoredJsonConverter<T>() : ValueConverter<T, string>(v => StoredJson.Write(v), json => StoredJson.Read<T>(json))
    where T : class;

internal static class StoredJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new Trusting(), new Lists() },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { AllowMissingOptional } },
    };

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Options) ?? throw new JsonException($"The stored {typeof(T).Name} is null.");

    public static string Write(object value, Type type) => JsonSerializer.Serialize(value, type, Options);

    public static object Read(string json, Type type) => JsonSerializer.Deserialize(json, type, Options) ?? throw new JsonException($"The stored {type.Name} is null.");

    /// <summary>A field added to the record later is not in the rows stored before.</summary>
    private static void AllowMissingOptional(JsonTypeInfo type)
    {
        foreach (var property in type.Properties.Where(p => p.IsRequired && p.IsSetNullable)) property.IsRequired = false;
    }

    /// <summary>Goes before the converter that value objects carry themselves, which checks input.</summary>
    private sealed class Trusting : JsonConverterFactory
    {
        public override bool CanConvert(Type type) => ValueOf(type) is not null;

        public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(typeof(Converter<,>).MakeGenericType(type, ValueOf(type)!))!;

        private static Type? ValueOf(Type type) => type.GetInterfaces()
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IValueObject<,>) && i.GenericTypeArguments[0] == type)?.GenericTypeArguments[1];

        private sealed class Converter<TSelf, TValue> : JsonConverter<TSelf>
            where TSelf : IValueObject<TSelf, TValue>
            where TValue : notnull
        {
            public override TSelf Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
                TSelf.Trust(JsonSerializer.Deserialize<TValue>(ref reader, options) ?? throw new JsonException($"The stored {type.Name} is null."));

            public override void Write(Utf8JsonWriter writer, TSelf value, JsonSerializerOptions options) => JsonSerializer.Serialize(writer, value.Value, options);
        }
    }

    private sealed class Lists : JsonConverterFactory
    {
        public override bool CanConvert(Type type) => ConverterOf(type) is not null;

        public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(ConverterOf(type)!.MakeGenericType(type.GenericTypeArguments))!;

        private static Type? ConverterOf(Type type)
        {
            if (!type.IsGenericType) return null;
            var list = type.GetGenericTypeDefinition();
            return list == typeof(ValueList<>) ? typeof(Values<>)
                : list == typeof(NonEmptyList<>) ? typeof(NonEmpty<>)
                : list == typeof(EntityList<>) ? typeof(Entities<>) : null;
        }

        private static List<T> ReadItems<T>(ref Utf8JsonReader reader, JsonSerializerOptions options) =>
            JsonSerializer.Deserialize<List<T>>(ref reader, options) is { } items && !items.Contains(default!) | typeof(T).IsValueType
                ? items
                : throw new JsonException("A stored list has an empty item.");

        private sealed class Values<T> : JsonConverter<ValueList<T>>
        {
            public override ValueList<T> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => ValueList.From(ReadItems<T>(ref reader, options));

            public override void Write(Utf8JsonWriter writer, ValueList<T> value, JsonSerializerOptions options) => JsonSerializer.Serialize<IEnumerable<T>>(writer, value, options);
        }

        /// <summary>Rows hold entities of their own; only messages have them inside.</summary>
        private sealed class Entities<T> : JsonConverter<EntityList<T>>
            where T : class, IEntity
        {
            public override EntityList<T> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => EntityList.From(ReadItems<T>(ref reader, options));

            public override void Write(Utf8JsonWriter writer, EntityList<T> value, JsonSerializerOptions options) => JsonSerializer.Serialize<IEnumerable<T>>(writer, value, options);
        }

        private sealed class NonEmpty<T> : JsonConverter<NonEmptyList<T>>
        {
            public override NonEmptyList<T> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
                NonEmptyList<T>.TryFrom(ReadItems<T>(ref reader, options)) ?? throw new JsonException("A stored list that needs an item has none.");

            public override void Write(Utf8JsonWriter writer, NonEmptyList<T> value, JsonSerializerOptions options) => JsonSerializer.Serialize<IEnumerable<T>>(writer, value, options);
        }
    }
}
