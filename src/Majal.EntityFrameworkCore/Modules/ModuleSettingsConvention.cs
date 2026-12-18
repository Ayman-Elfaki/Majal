namespace Majal;

#nullable enable

/// <summary>
/// Configures every concrete <see cref="ModuleSettingRecord{TScopeKey}"/> entity: maps it to the <c>settings</c> table
/// inside its module schema (unless explicitly configured with <c>ToTable</c>), sets <c>SectionKey</c> max length and
/// required constraint, maps <c>PayloadJson</c> to column <c>payload</c> (with optional provider column type), and
/// adds a unique index on <c>(SectionKey, ScopeKey)</c>.
/// </summary>
public sealed class ModuleSettingsConvention : global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IModelFinalizingConvention
{
    private readonly string? _columnType;

    /// <summary>Creates the convention.</summary>
    /// <param name="options">Optional settings storage configuration.</param>
    public ModuleSettingsConvention(ModuleSettingsOptions? options = null)
    {
        _columnType = options?.ColumnType;
    }

    /// <inheritdoc />
    public void ProcessModelFinalizing(
        global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder modelBuilder,
        global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IConventionContext<global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder> context)
    {
        foreach (var entityType in modelBuilder.Metadata.GetEntityTypes())
        {
            if (entityType.BaseType is not null || entityType.IsOwned() || entityType.HasSharedClrType) continue;
            if (!IsModuleSettingRecord(entityType.ClrType)) continue;

            var tableSource = global::Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetTableNameConfigurationSource(entityType);
            if (!Overrides(tableSource))
            {
                var schema = global::Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetSchema(entityType);
                global::Microsoft.EntityFrameworkCore.RelationalEntityTypeBuilderExtensions.ToTable(entityType.Builder, "settings", schema);
            }

            if (entityType.FindProperty(nameof(ModuleSettingRecord<object>.SectionKey)) is { } sectionKey)
            {
                sectionKey.Builder.HasMaxLength(ModuleSettingRecord.MaxSectionKeyLength);
                sectionKey.Builder.IsRequired(true);
            }

            if (entityType.FindProperty(nameof(ModuleSettingRecord<object>.PayloadJson)) is { } payload)
            {
                global::Microsoft.EntityFrameworkCore.RelationalPropertyBuilderExtensions.HasColumnName(payload.Builder, "payload");
                payload.Builder.IsRequired(true);
                if (!string.IsNullOrWhiteSpace(_columnType))
                    global::Microsoft.EntityFrameworkCore.RelationalPropertyBuilderExtensions.HasColumnType(payload.Builder, _columnType);
            }

            var sectionProp = entityType.FindProperty(nameof(ModuleSettingRecord<object>.SectionKey));
            var scopeProp = entityType.FindProperty(nameof(ModuleSettingRecord<object>.ScopeKey));
            if (sectionProp is not null && scopeProp is not null)
            {
                var index = entityType.Builder.HasIndex(new[] { sectionProp, scopeProp });
                if (index is not null)
                {
                    index.IsUnique(true);
                    global::Microsoft.EntityFrameworkCore.RelationalIndexBuilderExtensions.HasDatabaseName(index, "ix_settings_section_scope");
                }
            }
        }
    }

    private static bool IsModuleSettingRecord(global::System.Type type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(ModuleSettingRecord<>))
                return true;
        }

        return false;
    }

    private static bool Overrides(global::Microsoft.EntityFrameworkCore.Metadata.ConfigurationSource? source) =>
        source is global::Microsoft.EntityFrameworkCore.Metadata.ConfigurationSource.Explicit
            or global::Microsoft.EntityFrameworkCore.Metadata.ConfigurationSource.DataAnnotation;
}
