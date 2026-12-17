namespace Majal;

#nullable enable

/// <summary>
/// Indexes the columns Majal knows every query filters or orders on, unless an index (or key) already starts with them:
/// <list type="bullet">
/// <item>a <see cref="ScopeKeyAttribute"/> property, which the scope filter compares on every query;</item>
/// <item>a single id marked <see cref="ReferencesAttribute"/> (unless <c>Indexed = false</c>);</item>
/// <item><c>(SortOrder, Id)</c> on an <see cref="ISortable"/> entity, the order its lists are read in.</item>
/// </list>
/// Declaring your own index that starts with the column (a composite one, a unique one) replaces the inferred one.
/// </summary>
public sealed class InferredIndexConvention : global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IModelFinalizingConvention
{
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
                             MajalReferences.Find(info) is { Indexed: true, IsCollection: false };
                if (wanted) Ensure(entityType, [property]);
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
