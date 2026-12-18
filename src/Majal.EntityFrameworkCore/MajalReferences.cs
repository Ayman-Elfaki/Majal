namespace Majal;

#nullable enable

/// <summary>A property marked <see cref="ReferencesAttribute"/> (or its generic form).</summary>
/// <param name="Property">The id property, or the list of ids.</param>
/// <param name="EntityType">The referenced entity type.</param>
/// <param name="Indexed">Whether a single id gets an index.</param>
/// <param name="IdType">The type of one id (a nullable id's underlying type, or a list's element type).</param>
/// <param name="IsCollection">Whether the property holds several ids.</param>
public sealed record EntityReference(
    global::System.Reflection.PropertyInfo Property,
    global::System.Type EntityType,
    bool Indexed,
    global::System.Type IdType,
    bool IsCollection);

/// <summary>A reference <see cref="MajalReferences.EnsureReferencesExistAsync(global::Microsoft.EntityFrameworkCore.DbContext, object, global::System.Threading.CancellationToken)"/> found missing.</summary>
/// <param name="Entity">The entity whose reference was checked.</param>
/// <param name="Reference">The <see cref="ReferencesAttribute"/> property that names a missing row.</param>
/// <param name="Code">Majal's error code, <c>unknown_&lt;entity&gt;</c> in snake case, such as <c>unknown_branch</c>.</param>
/// <param name="Message">Majal's message, such as <c>The chosen branch does not exist.</c></param>
public sealed record MissingReference(object Entity, EntityReference Reference, string Code, string Message);

/// <summary>
/// Implemented by a <c>DbContext</c> to choose the exception <see cref="MajalReferences.EnsureReferencesExistAsync(global::Microsoft.EntityFrameworkCore.DbContext, object, global::System.Threading.CancellationToken)"/>
/// throws for a missing reference, such as the application's own domain exception with its own error codes.
/// </summary>
public interface IMissingReferenceErrors
{
    /// <summary>The exception to throw for <paramref name="missing"/>.</summary>
    global::System.Exception MissingReference(MissingReference missing);
}

/// <summary>Reads <see cref="ReferencesAttribute"/> declarations and checks that referenced entities exist.</summary>
public static class MajalReferences
{
    private static readonly global::System.Collections.Concurrent.ConcurrentDictionary<global::System.Type, EntityReference[]> Cache = new();

    private static readonly global::System.Reflection.MethodInfo AllVisible =
        typeof(MajalQueryableExtensions).GetMethod(nameof(MajalQueryableExtensions.AllVisibleAsync))!;

    private static readonly global::System.Reflection.MethodInfo SetMethod =
        global::System.Linq.Enumerable.Single(
            typeof(global::Microsoft.EntityFrameworkCore.DbContext).GetMethods(),
            m => m.Name == nameof(global::Microsoft.EntityFrameworkCore.DbContext.Set) && m.IsGenericMethod && m.GetParameters().Length == 0);

    /// <summary>The references <paramref name="type"/> declares, including those of its base types.</summary>
    public static global::System.Collections.Generic.IReadOnlyList<EntityReference> For(global::System.Type type) =>
        Cache.GetOrAdd(type, Read);

    /// <summary>The reference declared on <paramref name="property"/>, if any.</summary>
    public static EntityReference? Find(global::System.Reflection.PropertyInfo property)
    {
        foreach (var attribute in property.GetCustomAttributes(inherit: false))
        {
            var attributeType = attribute.GetType();
            if (attributeType != typeof(ReferencesAttribute) &&
                !(attributeType.IsGenericType && attributeType.GetGenericTypeDefinition() == typeof(ReferencesAttribute<>)))
                continue;

            var entityType = (global::System.Type)attributeType.GetProperty(nameof(ReferencesAttribute.EntityType))!.GetValue(attribute)!;
            var indexed = (bool)attributeType.GetProperty(nameof(ReferencesAttribute.Indexed))!.GetValue(attribute)!;
            var (idType, isCollection) = IdShape(property.PropertyType);
            return new EntityReference(property, entityType, indexed, idType, isCollection);
        }

        return null;
    }

    /// <summary>
    /// Throws a <see cref="DomainException"/> unless every id in the <see cref="ReferencesAttribute"/> properties of
    /// <paramref name="entity"/> names a row the context can see: soft-deleted rows and rows outside the current scope
    /// count as missing. Empty ids (<see langword="null"/>, <c>Guid.Empty</c>, an empty list) are skipped. The code is
    /// <c>unknown_&lt;entity&gt;</c> in snake case, such as <c>unknown_branch</c>. A context that implements
    /// <see cref="IMissingReferenceErrors"/> throws its own exception instead.
    /// </summary>
    public static global::System.Threading.Tasks.Task EnsureReferencesExistAsync(
        this global::Microsoft.EntityFrameworkCore.DbContext context,
        object entity,
        global::System.Threading.CancellationToken cancellationToken = default) =>
        EnsureReferencesExistAsync(context, entity, onMissing: null, cancellationToken);

    /// <summary>
    /// Checks every <see cref="ReferencesAttribute"/> id of <paramref name="entity"/> as
    /// <see cref="EnsureReferencesExistAsync(global::Microsoft.EntityFrameworkCore.DbContext, object, global::System.Threading.CancellationToken)"/>
    /// does, and throws the exception <paramref name="onMissing"/> makes for the first missing reference.
    /// </summary>
    /// <param name="context">The context to look the rows up in.</param>
    /// <param name="entity">The entity whose references to check.</param>
    /// <param name="onMissing">
    /// Makes the exception for a missing reference; when <see langword="null"/>, the context's
    /// <see cref="IMissingReferenceErrors"/>, or else a <see cref="DomainException"/>.
    /// </param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public static async global::System.Threading.Tasks.Task EnsureReferencesExistAsync(
        this global::Microsoft.EntityFrameworkCore.DbContext context,
        object entity,
        global::System.Func<MissingReference, global::System.Exception>? onMissing,
        global::System.Threading.CancellationToken cancellationToken = default)
    {
        if (context is null) throw new global::System.ArgumentNullException(nameof(context));
        if (entity is null) throw new global::System.ArgumentNullException(nameof(entity));

        foreach (var reference in For(entity.GetType()))
        {
            var ids = Ids(reference, reference.Property.GetValue(entity));
            if (ids.Count == 0) continue;

            var entityIdType = IdTypeOf(reference.EntityType)
                ?? throw new global::System.InvalidOperationException(
                    $"{reference.EntityType.Name}, referenced by {entity.GetType().Name}.{reference.Property.Name}, is not an entity.");
            if (entityIdType != reference.IdType)
                throw new global::System.InvalidOperationException(
                    $"{entity.GetType().Name}.{reference.Property.Name} holds {reference.IdType.Name} ids, but {reference.EntityType.Name} has a {entityIdType.Name} id.");

            var typedIds = global::System.Array.CreateInstance(entityIdType, ids.Count);
            for (var i = 0; i < ids.Count; i++) typedIds.SetValue(ids[i], i);

            var set = SetMethod.MakeGenericMethod(reference.EntityType).Invoke(context, null)!;
            var check = (global::System.Threading.Tasks.Task<bool>)AllVisible
                .MakeGenericMethod(reference.EntityType, entityIdType)
                .Invoke(null, [set, typedIds, cancellationToken])!;
            if (await check.ConfigureAwait(false)) continue;

            var name = Words(reference.EntityType.Name);
            var message = reference.IsCollection
                ? $"One or more of the chosen {name} records do not exist."
                : $"The chosen {name} does not exist.";
            var missing = new MissingReference(entity, reference, "unknown_" + name.Replace(' ', '_'), message);
            throw onMissing?.Invoke(missing)
                  ?? (context as IMissingReferenceErrors)?.MissingReference(missing)
                  ?? new DomainException(missing.Message, missing.Code);
        }
    }

    private static EntityReference[] Read(global::System.Type type)
    {
        var found = new global::System.Collections.Generic.List<EntityReference>();
        for (var current = type; current is not null && current != typeof(object); current = current.BaseType)
        {
            foreach (var property in current.GetProperties(
                         global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.Public |
                         global::System.Reflection.BindingFlags.NonPublic | global::System.Reflection.BindingFlags.DeclaredOnly))
            {
                if (Find(property) is { } reference) found.Add(reference);
            }
        }

        return found.ToArray();
    }

    private static (global::System.Type IdType, bool IsCollection) IdShape(global::System.Type type)
    {
        if (type != typeof(string) && !type.IsValueType)
        {
            foreach (var contract in type.IsInterface ? global::System.Linq.Enumerable.Prepend(type.GetInterfaces(), type) : type.GetInterfaces())
            {
                if (contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(global::System.Collections.Generic.IEnumerable<>))
                {
                    var element = contract.GetGenericArguments()[0];
                    return (global::System.Nullable.GetUnderlyingType(element) ?? element, true);
                }
            }
        }

        return (global::System.Nullable.GetUnderlyingType(type) ?? type, false);
    }

    private static global::System.Collections.Generic.List<object> Ids(EntityReference reference, object? value)
    {
        var ids = new global::System.Collections.Generic.List<object>();
        if (value is null) return ids;

        if (reference.IsCollection)
        {
            foreach (var item in (global::System.Collections.IEnumerable)value) Add(item);
        }
        else
        {
            Add(value);
        }

        return ids;

        void Add(object? id)
        {
            if (id is null) return;
            if (id.GetType().IsValueType && id.Equals(global::System.Activator.CreateInstance(id.GetType()))) return;
            if (!ids.Contains(id)) ids.Add(id);
        }
    }

    private static global::System.Type? IdTypeOf(global::System.Type entityType)
    {
        foreach (var contract in entityType.GetInterfaces())
        {
            if (contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IEntity<>))
                return contract.GetGenericArguments()[0];
        }

        return null;
    }

    private static string Words(string name)
    {
        var builder = new global::System.Text.StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c) && i > 0 && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1]))))
                builder.Append(' ');
            builder.Append(char.ToLowerInvariant(c));
        }

        return builder.ToString();
    }
}
