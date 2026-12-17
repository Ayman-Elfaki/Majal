namespace Majal;

#nullable enable

/// <summary>
/// Maps <see cref="EncapsulatedAttribute"/> collections through their generated backing field: a collection of entities
/// stays a navigation and a collection of primitives (ids, strings, numbers, enums, dates) a primitive collection, both
/// as EF Core discovers them; any other element (a record, a value object) is stored as one JSON column named after the
/// property, with a comparer that sees items added or removed in place. Explicit configuration wins.
/// </summary>
public sealed class EncapsulatedCollectionConvention : global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IEntityTypeAddedConvention
{
    private const global::System.Reflection.BindingFlags DeclaredInstance =
        global::System.Reflection.BindingFlags.Public | global::System.Reflection.BindingFlags.NonPublic |
        global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.DeclaredOnly;

    /// <inheritdoc />
    public void ProcessEntityTypeAdded(
        global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionEntityTypeBuilder entityTypeBuilder,
        global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IConventionContext<global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionEntityTypeBuilder> context)
    {
        var entityType = entityTypeBuilder.Metadata;
        if (entityType.HasSharedClrType) return;

        foreach (var property in entityType.ClrType.GetProperties(DeclaredInstance))
        {
            if (!global::System.Attribute.IsDefined(property, typeof(EncapsulatedAttribute))) continue;
            if (entityType.IsIgnored(property.Name)) continue;
            if (ElementType(property.PropertyType) is not { } element || IsEntity(element)) continue;

            if (IsPrimitive(element) && !IsSet(property.PropertyType))
            {
                // EF Core doesn't discover a read-only collection interface on its own. Its primitive collections
                // must be ordered lists, so a set goes to JSON below.
#if NET11_0_OR_GREATER
                entityTypeBuilder.PrimitiveCollection(property, element);
#else
                entityTypeBuilder.Property(property)?.Metadata.SetElementType(element);
#endif
                continue;
            }

            var builder = entityTypeBuilder.Property(property);
            if (builder is null) continue;

            // Read back into the backing field's own type: JSON can't create an interface such as IReadOnlySet<T>.
            var storage = property.DeclaringType!.GetField(
                    "_" + char.ToLowerInvariant(property.Name[0]) + property.Name.Substring(1),
                    global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.NonPublic)?.FieldType
                ?? property.PropertyType;
            var create = typeof(EncapsulatedCollectionConvention)
                .GetMethod(nameof(Json), global::System.Reflection.BindingFlags.NonPublic | global::System.Reflection.BindingFlags.Static)!
                .MakeGenericMethod(property.PropertyType, storage);
            var (converter, comparer) = ((global::Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter,
                global::Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer))create.Invoke(null, null)!;
            builder.HasConversion(converter);
            builder.HasValueComparer(comparer);
        }
    }

    private static global::System.Type? ElementType(global::System.Type type) =>
        type.IsGenericType && type.GetGenericArguments().Length == 1 ? type.GetGenericArguments()[0] : null;

    private static (global::Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter,
        global::Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer) Json<TCollection, TStorage>()
        where TStorage : TCollection =>
        (new global::Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<TCollection, string>(
                value => MajalJson.Serialize(value, null),
                json => MajalJson.Deserialize<TStorage>(json, null)),
            new global::Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<TCollection>(
                (left, right) => MajalJson.Serialize(left, null) == MajalJson.Serialize(right, null),
                value => MajalJson.Serialize(value, null).GetHashCode(),
                value => MajalJson.Deserialize<TStorage>(MajalJson.Serialize(value, null), null)));

    private static bool IsSet(global::System.Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(global::System.Collections.Generic.IReadOnlySet<>);

    private static bool IsEntity(global::System.Type type)
    {
        foreach (var contract in type.GetInterfaces())
            if (contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IEntity<>)) return true;
        return false;
    }

    private static bool IsPrimitive(global::System.Type type)
    {
        type = global::System.Nullable.GetUnderlyingType(type) ?? type;
        return type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) ||
               type == typeof(global::System.Guid) || type == typeof(global::System.DateTime) ||
               type == typeof(global::System.DateTimeOffset) || type == typeof(global::System.TimeSpan) ||
               type == typeof(global::System.DateOnly) || type == typeof(global::System.TimeOnly);
    }
}
