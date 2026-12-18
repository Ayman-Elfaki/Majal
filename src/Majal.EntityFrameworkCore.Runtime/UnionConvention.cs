#if NET11_0_OR_GREATER
namespace Majal;

#nullable enable

/// <summary>
/// Stores every property whose type is a C# 15 union (a <c>union</c> declaration, or a custom type marked
/// <see cref="global::System.Runtime.CompilerServices.UnionAttribute"/>) as one JSON column named after the property,
/// tagged with its case: <c>{"$case":"CardPayment","value":{...}}</c>. The tag is what lets two cases of the same JSON
/// shape (two records) be read back. A union with no value is stored as JSON <c>null</c>, and a nullable union
/// (<c>Payment?</c>) that is <see langword="null"/> as a database <c>NULL</c>. Explicit configuration wins: a
/// <c>HasConversion</c> of your own replaces this one, and <c>Ignore(...)</c> leaves the property unmapped.
/// <see cref="UnionStorageOptions"/> set the column's store type (<c>jsonb</c>) and the serializer options.
/// </summary>
/// <remarks>Only in the .NET 11 build: unions need the .NET 11 runtime.</remarks>
public sealed class UnionConvention : global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IEntityTypeAddedConvention
{
    private const global::System.Reflection.BindingFlags DeclaredInstance =
        global::System.Reflection.BindingFlags.Public | global::System.Reflection.BindingFlags.NonPublic |
        global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.DeclaredOnly;

    private readonly string? _columnType;
    private readonly global::System.Text.Json.JsonSerializerOptions _json;

    /// <summary>Creates the convention with the default options: JSON text columns, System.Text.Json's web defaults.</summary>
    public UnionConvention()
        : this(null)
    {
    }

    /// <summary>Creates the convention.</summary>
    /// <param name="options">How to store the unions; the defaults when <see langword="null"/>.</param>
    public UnionConvention(UnionStorageOptions? options)
    {
        _columnType = options?.ColumnType;
        _json = MajalUnions.WithTaggedUnions(options?.JsonOptions);
    }

    /// <inheritdoc />
    public void ProcessEntityTypeAdded(
        global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionEntityTypeBuilder entityTypeBuilder,
        global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IConventionContext<global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionEntityTypeBuilder> context)
    {
        var entityType = entityTypeBuilder.Metadata;
        if (MajalUnions.IsUnion(entityType.ClrType))
        {
            // Navigation discovery took a class-based union for an entity; it is a value stored on its owner.
            entityTypeBuilder.ModelBuilder.HasNoEntityType(entityType);
            context.StopProcessing();
            return;
        }

        if (entityType.HasSharedClrType) return;

        foreach (var property in entityType.ClrType.GetProperties(DeclaredInstance))
        {
            if (property.GetIndexParameters().Length > 0) continue;
            var unionType = global::System.Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (!MajalUnions.IsUnion(unionType)) continue;
            if (entityType.IsIgnored(property.Name)) continue;

            var builder = entityTypeBuilder.Property(property);
            if (builder is null) continue;

            var create = typeof(UnionConvention)
                .GetMethod(nameof(Json), global::System.Reflection.BindingFlags.NonPublic | global::System.Reflection.BindingFlags.Static)!
                .MakeGenericMethod(unionType);
            var (converter, comparer) = ((global::Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter,
                global::Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer))create.Invoke(null, [_json])!;
            builder.HasConversion(converter);
            builder.HasValueComparer(comparer);
            if (_columnType is { } columnType)
                global::Microsoft.EntityFrameworkCore.RelationalPropertyBuilderExtensions.HasColumnType(builder, columnType);
        }
    }

    private static (global::Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter,
        global::Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer) Json<TUnion>(
        global::System.Text.Json.JsonSerializerOptions options) =>
        (new MajalJsonConverter<TUnion>(options), new MajalJsonComparer<TUnion>(options));
}

/// <summary>
/// Reads and writes a C# 15 union as an object tagged with its case, <c>{"$case":"CardPayment","value":{...}}</c>,
/// instead of System.Text.Json's untagged form, which writes the case's value alone and can't tell two object cases
/// apart when reading. Add it to an API's serializer options to give clients the same tagged form:
/// <c>options.SerializerOptions.Converters.Add(new MajalUnionJsonConverterFactory())</c>.
/// </summary>
public sealed class MajalUnionJsonConverterFactory : global::System.Text.Json.Serialization.JsonConverterFactory
{
    /// <inheritdoc />
    public override bool CanConvert(global::System.Type typeToConvert) => MajalUnions.IsUnion(typeToConvert);

    /// <inheritdoc />
    public override global::System.Text.Json.Serialization.JsonConverter CreateConverter(
        global::System.Type typeToConvert,
        global::System.Text.Json.JsonSerializerOptions options) =>
        (global::System.Text.Json.Serialization.JsonConverter)global::System.Activator.CreateInstance(
            typeof(MajalUnionJsonConverter<>).MakeGenericType(typeToConvert))!;
}

/// <summary>Reads and writes <typeparamref name="TUnion"/> tagged with its case; see <see cref="MajalUnionJsonConverterFactory"/>.</summary>
/// <typeparam name="TUnion">The union type.</typeparam>
public sealed class MajalUnionJsonConverter<TUnion> : global::System.Text.Json.Serialization.JsonConverter<TUnion>
{
    /// <summary>The name of the property that holds the case's name.</summary>
    public const string CaseProperty = "$case";

    /// <summary>The name of the property that holds the case's value.</summary>
    public const string ValueProperty = "value";

    private readonly MajalUnionShape _shape = MajalUnionShape.Of(typeof(TUnion));

    /// <inheritdoc />
    public override TUnion? Read(
        ref global::System.Text.Json.Utf8JsonReader reader,
        global::System.Type typeToConvert,
        global::System.Text.Json.JsonSerializerOptions options)
    {
        if (reader.TokenType == global::System.Text.Json.JsonTokenType.Null) return default;

        using var document = global::System.Text.Json.JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        if (root.ValueKind != global::System.Text.Json.JsonValueKind.Object ||
            !root.TryGetProperty(CaseProperty, out var tag) ||
            tag.ValueKind != global::System.Text.Json.JsonValueKind.String)
            throw new global::System.Text.Json.JsonException(
                $"Expected {{\"{CaseProperty}\": \"<case>\", \"{ValueProperty}\": ...}} for the union {typeof(TUnion)}.");

        var name = tag.GetString()!;
        var @case = _shape.Find(name) ?? throw new global::System.Text.Json.JsonException(
            $"The union {typeof(TUnion)} has no case named '{name}'. Its cases are: {string.Join(", ", _shape.CaseNames)}.");

        var value = root.TryGetProperty(ValueProperty, out var element)
            ? global::System.Text.Json.JsonSerializer.Deserialize(element, @case.Type, options)
            : null;
        return value is null ? default : (TUnion)@case.Create(value);
    }

    /// <inheritdoc />
    public override void Write(
        global::System.Text.Json.Utf8JsonWriter writer,
        TUnion value,
        global::System.Text.Json.JsonSerializerOptions options)
    {
        var content = value is null ? null : _shape.ValueOf(value);
        if (content is null)
        {
            writer.WriteNullValue();
            return;
        }

        var @case = _shape.Find(content.GetType()) ?? throw new global::System.Text.Json.JsonException(
            $"The union {typeof(TUnion)} holds a {content.GetType()}, which is none of its cases.");
        writer.WriteStartObject();
        writer.WriteString(CaseProperty, @case.Name);
        writer.WritePropertyName(ValueProperty);
        global::System.Text.Json.JsonSerializer.Serialize(writer, content, @case.Type, options);
        writer.WriteEndObject();
    }
}

/// <summary>Helpers for C# 15 unions.</summary>
public static class MajalUnions
{
    /// <summary>
    /// Whether <paramref name="type"/> is a union: a <c>union</c> declaration, or a type marked
    /// <see cref="global::System.Runtime.CompilerServices.UnionAttribute"/>.
    /// </summary>
    public static bool IsUnion(global::System.Type type) =>
        type is not null && global::System.Attribute.IsDefined(type, typeof(global::System.Runtime.CompilerServices.UnionAttribute), inherit: false);

    /// <summary>The cases of <paramref name="unionType"/>, by the names they are stored under.</summary>
    /// <exception cref="global::System.ArgumentException"><paramref name="unionType"/> is not a union.</exception>
    public static global::System.Collections.Generic.IReadOnlyDictionary<string, global::System.Type> CasesOf(global::System.Type unionType)
    {
        var shape = MajalUnionShape.Of(unionType);
        var cases = new global::System.Collections.Generic.Dictionary<string, global::System.Type>(global::System.StringComparer.Ordinal);
        foreach (var @case in shape.Cases) cases.Add(@case.Name, @case.Type);
        return cases;
    }

    /// <summary>
    /// A copy of <paramref name="options"/> (System.Text.Json's web defaults when <see langword="null"/>) that writes
    /// unions tagged with their case, through <see cref="MajalUnionJsonConverterFactory"/>.
    /// </summary>
    public static global::System.Text.Json.JsonSerializerOptions WithTaggedUnions(global::System.Text.Json.JsonSerializerOptions? options)
    {
        var copy = new global::System.Text.Json.JsonSerializerOptions(options ?? MajalJson.DefaultOptions);
        copy.Converters.Insert(0, new MajalUnionJsonConverterFactory());
        return copy;
    }
}

/// <summary>A union's cases and how to read and build it, found once per union type.</summary>
internal sealed class MajalUnionShape
{
    private static readonly global::System.Collections.Concurrent.ConcurrentDictionary<global::System.Type, MajalUnionShape> Shapes = new();

    private readonly global::System.Func<object, object?> _value;

    private MajalUnionShape(global::System.Collections.Generic.List<MajalUnionCase> cases, global::System.Func<object, object?> value)
    {
        Cases = cases;
        _value = value;
    }

    public global::System.Collections.Generic.IReadOnlyList<MajalUnionCase> Cases { get; }

    public global::System.Collections.Generic.IEnumerable<string> CaseNames => global::System.Linq.Enumerable.Select(Cases, c => c.Name);

    public static MajalUnionShape Of(global::System.Type unionType) => Shapes.GetOrAdd(unionType, Build);

    public object? ValueOf(object union) => _value(union);

    public MajalUnionCase? Find(string name)
    {
        foreach (var @case in Cases)
            if (string.Equals(@case.Name, name, global::System.StringComparison.Ordinal)) return @case;
        return null;
    }

    public MajalUnionCase? Find(global::System.Type runtimeType)
    {
        foreach (var @case in Cases)
            if (@case.Type == runtimeType) return @case;
        foreach (var @case in Cases)
            if (@case.Type.IsAssignableFrom(runtimeType)) return @case;
        return null;
    }

    private static MajalUnionShape Build(global::System.Type unionType)
    {
        if (!MajalUnions.IsUnion(unionType))
            throw new global::System.ArgumentException($"{unionType} is not a union.", nameof(unionType));

        const global::System.Reflection.BindingFlags publicStatic =
            global::System.Reflection.BindingFlags.Public | global::System.Reflection.BindingFlags.Static;
        var cases = new global::System.Collections.Generic.List<MajalUnionCase>();
        global::System.Func<object, object?> value;

        // A union member provider: the union's members are on a nested IUnionMembers interface it implements.
        var members = unionType.GetNestedType("IUnionMembers", global::System.Reflection.BindingFlags.Public);
        if (members is { IsInterface: true } && members.IsAssignableFrom(unionType))
        {
            foreach (var create in members.GetMethods(publicStatic))
            {
                if (create.Name != "Create" || create.GetParameters().Length != 1 || create.ReturnType != unionType) continue;
                var method = create;
                cases.Add(new MajalUnionCase(CaseType(create.GetParameters()[0].ParameterType), v => method.Invoke(null, [v])!));
            }

            var property = members.GetProperty("Value")!;
            value = union => property.GetValue(union);
        }
        else
        {
            foreach (var constructor in unionType.GetConstructors())
            {
                var parameters = constructor.GetParameters();
                if (parameters.Length != 1 || parameters[0].ParameterType.IsByRef && !parameters[0].IsIn) continue;
                var ctor = constructor;
                cases.Add(new MajalUnionCase(CaseType(parameters[0].ParameterType), v => ctor.Invoke([v])));
            }

            if (typeof(global::System.Runtime.CompilerServices.IUnion).IsAssignableFrom(unionType))
            {
                value = union => ((global::System.Runtime.CompilerServices.IUnion)union).Value;
            }
            else
            {
                var property = unionType.GetProperty("Value", global::System.Reflection.BindingFlags.Public | global::System.Reflection.BindingFlags.Instance)
                    ?? throw new global::System.InvalidOperationException($"The union {unionType} has no public Value property.");
                value = union => property.GetValue(union);
            }
        }

        var names = new global::System.Collections.Generic.HashSet<string>(global::System.StringComparer.Ordinal);
        foreach (var @case in cases)
            if (!names.Add(@case.Name))
                throw new global::System.InvalidOperationException(
                    $"The union {unionType} has two cases named '{@case.Name}', so they can't be told apart once stored. Give one case type another name.");

        return new MajalUnionShape(cases, value);
    }

    // The case of a Nullable<T> or `in` parameter is T.
    private static global::System.Type CaseType(global::System.Type parameterType)
    {
        if (parameterType.IsByRef) parameterType = parameterType.GetElementType()!;
        return global::System.Nullable.GetUnderlyingType(parameterType) ?? parameterType;
    }
}

/// <summary>One case of a union: its stored name, its type and how to build the union from a value of it.</summary>
internal sealed class MajalUnionCase(global::System.Type type, global::System.Func<object, object> create)
{
    public global::System.Type Type { get; } = type;

    /// <summary>The case type's name without its generic arity: <c>CardPayment</c>, <c>Some</c> for <c>Some&lt;T&gt;</c>.</summary>
    public string Name { get; } = type.IsGenericType ? type.Name.Substring(0, type.Name.IndexOf('`')) : type.Name;

    public object Create(object value) => create(value);
}
#endif
