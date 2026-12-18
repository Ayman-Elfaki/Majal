namespace Majal;

#nullable enable

/// <summary>
/// Indexes the columns Majal knows every query filters or orders on, unless an index (or key) already starts with them:
/// <list type="bullet">
/// <item>a <see cref="ScopeKeyAttribute"/> property, which the scope filter compares on every query;</item>
/// <item>a single id marked <see cref="ReferencesAttribute"/> (unless <c>Indexed = false</c>);</item>
/// <item><c>(SortOrder, Id)</c> on an <see cref="ISortable"/> entity, the order its lists are read in.</item>
/// </list>
/// <see cref="InferredIndexOptions"/> add an application's own scope or sortable interfaces and marker attributes.
/// Declaring your own index that starts with the column (a composite one, a unique one) replaces the inferred one.
/// Inferred indexes get EF Core's default names, the same as an unnamed <c>HasIndex</c>.
/// </summary>
public sealed class InferredIndexConvention : global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IModelFinalizingConvention
{
    private readonly InferredIndexOptions? _options;

    /// <summary>Creates the convention for Majal's own scope keys, references and sortables.</summary>
    public InferredIndexConvention()
        : this(null)
    {
    }

    /// <summary>Creates the convention.</summary>
    /// <param name="options">The application's own interfaces and attributes to index as well.</param>
    public InferredIndexConvention(InferredIndexOptions? options)
    {
        _options = options;
    }

    /// <inheritdoc />
    public void ProcessModelFinalizing(
        global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder modelBuilder,
        global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IConventionContext<global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder> context)
    {
        foreach (var entityType in modelBuilder.Metadata.GetEntityTypes())
        {
            if (entityType.IsOwned() || entityType.IsKeyless) continue;

            foreach (var property in entityType.GetDeclaredProperties())
            {
                if (property.PropertyInfo is not { } info) continue;

                var wanted = global::System.Attribute.IsDefined(info, typeof(ScopeKeyAttribute)) ||
                             MajalReferences.Find(info) is { Indexed: true, IsCollection: false } ||
                             (_options is not null && global::System.Linq.Enumerable.Any(_options.Attributes, a => global::System.Attribute.IsDefined(info, a)));
                if (wanted) Ensure(entityType, [property]);
            }

            if (_options is not null && entityType.BaseType is null)
            {
                foreach (var (contract, names) in _options.Contracts)
                {
                    if (!contract.IsAssignableFrom(entityType.ClrType)) continue;

                    var properties = new global::System.Collections.Generic.List<global::Microsoft.EntityFrameworkCore.Metadata.IConventionProperty>();
                    foreach (var name in names)
                    {
                        if (entityType.FindProperty(name) is not { } found) break;
                        properties.Add(found);
                    }

                    if (properties.Count == names.Length) Ensure(entityType, properties);
                }
            }

            if (entityType.BaseType is null &&
                typeof(ISortable).IsAssignableFrom(entityType.ClrType) &&
                entityType.FindProperty(nameof(ISortable.SortOrder)) is { } sortOrder &&
                entityType.FindPrimaryKey() is { Properties.Count: 1 } key)
            {
                Ensure(entityType, [sortOrder, key.Properties[0]]);
            }
        }
    }

    private static void Ensure(
        global::Microsoft.EntityFrameworkCore.Metadata.IConventionEntityType entityType,
        global::System.Collections.Generic.IReadOnlyList<global::Microsoft.EntityFrameworkCore.Metadata.IConventionProperty> properties)
    {
        var leading = properties[0];
        foreach (var index in entityType.GetIndexes())
            if (index.Properties[0] == leading) return;
        foreach (var key in entityType.GetKeys())
            if (key.Properties[0] == leading) return;

        entityType.Builder.HasIndex(properties);
    }
}
