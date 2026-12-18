namespace Majal;

#nullable enable

/// <summary>Stores a value as JSON text, with System.Text.Json's web defaults unless other options are given.</summary>
public sealed class MajalJsonConverter<T> : global::Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<T, string>
{
    /// <summary>Creates the converter with System.Text.Json's web defaults.</summary>
    public MajalJsonConverter()
        : this(null)
    {
    }

    /// <summary>Creates the converter.</summary>
    /// <param name="options">The serializer options; the web defaults when <see langword="null"/>.</param>
    public MajalJsonConverter(global::System.Text.Json.JsonSerializerOptions? options)
        : base(value => MajalJson.Serialize(value, options), json => MajalJson.Deserialize<T>(json, options))
    {
    }
}

/// <summary>
/// Compares values by their JSON, so that EF Core notices a change made inside a list or object (an item added in
/// place, a property set) and not only a new instance.
/// </summary>
public sealed class MajalJsonComparer<T> : global::Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<T>
{
    /// <summary>Creates the comparer with System.Text.Json's web defaults.</summary>
    public MajalJsonComparer()
        : this(null)
    {
    }

    /// <summary>Creates the comparer.</summary>
    /// <param name="options">The serializer options; the web defaults when <see langword="null"/>.</param>
    public MajalJsonComparer(global::System.Text.Json.JsonSerializerOptions? options)
        : base(
            (left, right) => MajalJson.Serialize(left, options) == MajalJson.Serialize(right, options),
            value => MajalJson.Serialize(value, options).GetHashCode(),
            value => MajalJson.Deserialize<T>(MajalJson.Serialize(value, options), options))
    {
    }
}

/// <summary>The JSON serialization behind <see cref="MajalJsonConverter{T}"/> and <see cref="MajalJsonComparer{T}"/>.</summary>
public static class MajalJson
{
    /// <summary>The options used when none are given: System.Text.Json's web defaults.</summary>
    public static global::System.Text.Json.JsonSerializerOptions DefaultOptions { get; } =
        new(global::System.Text.Json.JsonSerializerDefaults.Web);

    /// <summary>Serializes <paramref name="value"/>.</summary>
    public static string Serialize<T>(T value, global::System.Text.Json.JsonSerializerOptions? options) =>
        global::System.Text.Json.JsonSerializer.Serialize(value, options ?? DefaultOptions);

    /// <summary>Deserializes <paramref name="json"/>.</summary>
    public static T Deserialize<T>(string json, global::System.Text.Json.JsonSerializerOptions? options) =>
        global::System.Text.Json.JsonSerializer.Deserialize<T>(json, options ?? DefaultOptions)!;
}

/// <summary>Maps properties as JSON text columns.</summary>
public static class MajalJsonPropertyBuilderExtensions
{
    /// <summary>
    /// Stores the property as one JSON text column, with a comparer that detects changes made in place. Works on every
    /// provider; on PostgreSQL add <c>.HasColumnType("jsonb")</c> to store it as <c>jsonb</c>.
    /// </summary>
    /// <param name="builder">The property to map.</param>
    /// <param name="options">The serializer options; System.Text.Json's web defaults when <see langword="null"/>.</param>
    /// <returns>The same builder.</returns>
    public static global::Microsoft.EntityFrameworkCore.Metadata.Builders.PropertyBuilder<T> HasJsonConversion<T>(
        this global::Microsoft.EntityFrameworkCore.Metadata.Builders.PropertyBuilder<T> builder,
        global::System.Text.Json.JsonSerializerOptions? options = null)
    {
        if (builder is null) throw new global::System.ArgumentNullException(nameof(builder));

        return builder.HasConversion(new MajalJsonConverter<T>(options), new MajalJsonComparer<T>(options));
    }
}