namespace Majal;

#nullable enable

/// <summary>
/// Registers and maps the built-in <see cref="MajalSettingEntry"/> entity to a single <c>majal_settings</c> table
/// (customizable via <see cref="SettingsOptions"/>), so applications need no <c>*Setting</c> subclass, no
/// <c>DbSet</c>, and only a single migration regardless of how many <see cref="SettingsAttribute"/> sections they add.
/// </summary>
public sealed class SettingsConvention :
    global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IModelInitializedConvention,
    global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IModelFinalizingConvention
{
    private readonly SettingsOptions? _options;

    /// <summary>Creates the convention.</summary>
    /// <param name="options">Optional storage customization.</param>
    public SettingsConvention(SettingsOptions? options = null)
    {
        _options = options;
    }

    /// <inheritdoc />
    public void ProcessModelInitialized(
        global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder modelBuilder,
        global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IConventionContext<global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder> context)
    {
        modelBuilder.Entity(typeof(MajalSettingEntry), fromDataAnnotation: true);
    }

    /// <inheritdoc />
    public void ProcessModelFinalizing(
        global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder modelBuilder,
        global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IConventionContext<global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder> context)
    {
        var entityType = modelBuilder.Metadata.FindEntityType(typeof(MajalSettingEntry));
        if (entityType is null) return;

        var tableSource = global::Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetTableNameConfigurationSource(entityType);
        if (!Overrides(tableSource))
        {
            var tableName = string.IsNullOrWhiteSpace(_options?.TableName) ? "majal_settings" : _options!.TableName!.Trim();
            var schema = string.IsNullOrWhiteSpace(_options?.Schema) ? null : _options!.Schema!.Trim();
            global::Microsoft.EntityFrameworkCore.RelationalEntityTypeBuilderExtensions.ToTable(entityType.Builder, tableName, schema);
        }

        if (entityType.FindProperty(nameof(MajalSettingEntry.Module)) is { } module)
        {
            module.Builder.HasMaxLength(MajalSettingEntry.MaxModuleLength);
            module.Builder.IsRequired(true);
        }

        if (entityType.FindProperty(nameof(MajalSettingEntry.SectionKey)) is { } sectionKey)
        {
            sectionKey.Builder.HasMaxLength(MajalSettingEntry.MaxSectionKeyLength);
            sectionKey.Builder.IsRequired(true);
        }

        if (entityType.FindProperty(nameof(MajalSettingEntry.ScopeKey)) is { } scopeKey)
        {
            scopeKey.Builder.HasMaxLength(MajalSettingEntry.MaxScopeKeyLength);
            scopeKey.Builder.IsRequired(false);
        }

        if (entityType.FindProperty(nameof(MajalSettingEntry.PayloadJson)) is { } payload)
        {
            global::Microsoft.EntityFrameworkCore.RelationalPropertyBuilderExtensions.HasColumnName(payload.Builder, "payload");
            payload.Builder.IsRequired(true);
            if (!string.IsNullOrWhiteSpace(_options?.ColumnType))
                global::Microsoft.EntityFrameworkCore.RelationalPropertyBuilderExtensions.HasColumnType(payload.Builder, _options!.ColumnType);
        }

        var moduleProp = entityType.FindProperty(nameof(MajalSettingEntry.Module));
        var sectionProp = entityType.FindProperty(nameof(MajalSettingEntry.SectionKey));
        var scopeProp = entityType.FindProperty(nameof(MajalSettingEntry.ScopeKey));
        if (moduleProp is not null && sectionProp is not null && scopeProp is not null)
        {
            var index = entityType.Builder.HasIndex(new[] { moduleProp, sectionProp, scopeProp });
            if (index is not null)
            {
                index.IsUnique(true);
                global::Microsoft.EntityFrameworkCore.RelationalIndexBuilderExtensions.HasDatabaseName(index, "ix_majal_settings_module_section_scope");
            }
        }
    }

    private static bool Overrides(global::Microsoft.EntityFrameworkCore.Metadata.ConfigurationSource? source) =>
        source is global::Microsoft.EntityFrameworkCore.Metadata.ConfigurationSource.Explicit
            or global::Microsoft.EntityFrameworkCore.Metadata.ConfigurationSource.DataAnnotation;
}
