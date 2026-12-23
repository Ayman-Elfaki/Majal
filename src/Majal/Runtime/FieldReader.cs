using System.Text.Json;
using System.Text.Json.Serialization;

namespace Majal;

/// <summary>An input field: its value, or nothing when it was missing or wrong.</summary>
public readonly record struct Field<T>(bool HasValue, T Value)
{
    public T Or(T fallback) => HasValue ? Value : fallback;
}

/// <summary>
/// Reads the typed fields of one request and collects everything wrong with it, instead of stopping at the first
/// problem as a JSON deserializer does.
/// </summary>
public sealed class FieldReader
{
    /// <summary>How requests are read and responses are written.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly Func<string, JsonElement?> _source;
    private readonly string _path;
    private readonly List<Invalid> _errors;

    private FieldReader(Func<string, JsonElement?> source, string path, List<Invalid> errors)
    {
        _source = source;
        _path = path;
        _errors = errors;
    }

    /// <param name="source">Finds a top-level field by its camel case name.</param>
    public static FieldReader Create(Func<string, JsonElement?> source) => new(source, "", []);

    /// <summary>A request that cannot be read at all.</summary>
    public static FieldReader Unreadable(string message) => new(static _ => null, "", [new Invalid("", "malformed", message)]);

    public IReadOnlyList<Invalid> Errors => _errors;

    public bool HasErrors => _errors.Count > 0;

    /// <summary>A text from a route or query string as the JSON the readers expect.</summary>
    public static JsonElement FromText(string text) => JsonSerializer.SerializeToElement(text);

    /// <summary>The field of a JSON object, by its name in any casing.</summary>
    public static JsonElement? FromObject(JsonElement json, string name)
    {
        if (json.ValueKind != JsonValueKind.Object) return null;
        if (json.TryGetProperty(name, out var exact)) return exact;
        foreach (var property in json.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) return property.Value;
        }

        return null;
    }

    public Field<T> Scalar<T>(string name, bool required) =>
        Find(name, required) is { } json ? Convert<T>(json, _path + name) : default;

    public Field<TSelf> ValueObject<TSelf, TValue>(string name, bool required)
        where TSelf : IValueObject<TSelf, TValue>
        where TValue : notnull =>
        Find(name, required) is { } json ? ToValueObject<TSelf, TValue>(json, _path + name) : default;

    public Field<T> Object<T>(string name, bool required, Func<FieldReader, T?> read)
        where T : class =>
        Find(name, required) is { } json ? ToObject(json, _path + name, read) : default;

    public Field<ValueList<T>> List<T>(string name, bool required, Func<FieldReader, JsonElement, string, Field<T>> item) =>
        ReadItems(name, required, item) is { } items ? new(true, ValueList.From(items)) : default;

    public Field<NonEmptyList<T>> NonEmptyList<T>(string name, bool required, Func<FieldReader, JsonElement, string, Field<T>> item)
    {
        var before = _errors.Count;
        if (ReadItems(name, required, item) is not { } items) return default;
        if (Majal.NonEmptyList<T>.TryFrom(items) is { } list) return new(true, list);
        if (_errors.Count == before) Fail(_path + name, "empty", "At least one item is required.");
        return default;
    }

    public Field<EntityList<T>> EntityList<T>(string name, bool required, Func<FieldReader, JsonElement, string, Field<T>> item)
        where T : class, IEntity
    {
        if (ReadItems(name, required, item) is not { } items) return default;
        if (items.Select(i => i.Key).Distinct().Count() == items.Count) return new(true, Majal.EntityList.From(items));
        return Fail<EntityList<T>>(_path + name, "repeated", "The same id is there twice.");
    }

    public Field<T> Convert<T>(JsonElement json, string path)
    {
        // Route and query values are texts; System.Text.Json reads numbers from a text, but not true or false.
        if (typeof(T) == typeof(bool) && json.ValueKind == JsonValueKind.String && bool.TryParse(json.GetString(), out var flag))
        {
            return new(true, (T)(object)flag);
        }

        try
        {
            if (json.Deserialize<T>(JsonOptions) is { } value) return new(true, value);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
        }

        return Fail<T>(path, "malformed", $"This is not a valid {Describe(typeof(T))}.");
    }

    public Field<TSelf> ToValueObject<TSelf, TValue>(JsonElement json, string path)
        where TSelf : IValueObject<TSelf, TValue>
        where TValue : notnull
    {
        var raw = Convert<TValue>(json, path);
        if (!raw.HasValue) return default;
        return TSelf.TryCreate(raw.Value, out var value, out var refusal)
            ? new(true, value)
            : Fail<TSelf>(path, refusal.Code, refusal.Message);
    }

    public Field<T> ToObject<T>(JsonElement json, string path, Func<FieldReader, T?> read)
        where T : class
    {
        if (json.ValueKind != JsonValueKind.Object) return Fail<T>(path, "malformed", "This is not an object.");
        var nested = new FieldReader(field => FromObject(json, field), path + ".", _errors);
        return read(nested) is { } value ? new(true, value) : default;
    }

    private List<T>? ReadItems<T>(string name, bool required, Func<FieldReader, JsonElement, string, Field<T>> item)
    {
        if (Find(name, required) is not { } json) return null;
        if (json.ValueKind != JsonValueKind.Array)
        {
            Fail(_path + name, "malformed", "This is not a list.");
            return null;
        }

        var items = new List<T>();
        var index = 0;
        foreach (var element in json.EnumerateArray())
        {
            var field = item(this, element, $"{_path}{name}[{index++}]");
            if (field.HasValue) items.Add(field.Value);
        }

        return items;
    }

    private JsonElement? Find(string name, bool required)
    {
        if (_source(name) is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } json) return json;
        if (required) Fail(_path + name, "required", "This field is required.");
        return null;
    }

    private Field<T> Fail<T>(string path, string code, string message)
    {
        Fail(path, code, message);
        return default;
    }

    private void Fail(string path, string code, string message) => _errors.Add(new Invalid(path, code, message));

    private static string Describe(Type type) => type switch
    {
        _ when type == typeof(Guid) => "id",
        _ when type == typeof(string) => "text",
        { IsEnum: true } => $"value; use one of {string.Join(", ", Enum.GetNames(type))}",
        _ when type == typeof(DateTimeOffset) || type == typeof(DateTime) || type == typeof(DateOnly) => "date",
        _ when type == typeof(bool) => "true or false",
        _ when type.IsPrimitive || type == typeof(decimal) => "number",
        _ => "value",
    };
}
