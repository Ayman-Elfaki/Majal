namespace Majal;

#nullable enable

/// <summary>
/// Applies <see cref="TableNamingAttribute"/> and <see cref="DatabaseSchemaAttribute"/>: names each root entity's table
/// from its type name and puts it in the schema its namespace (or the entity itself) declares. Explicit configuration
/// wins, and views, SQL queries, functions, owned and shared-type entities are left alone.
/// </summary>
public sealed class TableNamingConvention : global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IModelFinalizingConvention
{
    private readonly TableNamingAttribute? _fallback;
    private readonly global::System.Func<string, string?>? _pluralize;

    /// <summary>Creates the convention.</summary>
    /// <param name="options">The fallback naming and the plurals of irregular words.</param>
    public TableNamingConvention(TableNamingOptions? options = null)
    {
        _fallback = options?.Fallback;
        _pluralize = options?.Pluralize;
    }

    /// <inheritdoc />
    public void ProcessModelFinalizing(
        global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder modelBuilder,
        global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IConventionContext<global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder> context)
    {
        foreach (var entityType in modelBuilder.Metadata.GetEntityTypes())
        {
            if (entityType.BaseType is not null || entityType.IsOwned() || entityType.HasSharedClrType) continue;
            if (global::Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetViewName(entityType) is not null ||
                global::Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetSqlQuery(entityType) is not null ||
                global::Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetFunctionName(entityType) is not null)
                continue;

            var clrType = entityType.ClrType;
            var naming = (TableNamingAttribute?)global::System.Attribute.GetCustomAttribute(clrType.Assembly, typeof(TableNamingAttribute)) ?? _fallback;
            var schema = SchemaFor(clrType);
            if (naming is null && schema is null) continue;

            var tableSource = global::Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetTableNameConfigurationSource(entityType);
            var tableName = naming is not null && !Overrides(tableSource)
                ? TableName(clrType.Name, naming, _pluralize)
                : global::Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetTableName(entityType);
            if (tableName is null) continue;

            var schemaSource = global::Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetSchemaConfigurationSource(entityType);
            var schemaName = schema is not null && !Overrides(schemaSource)
                ? schema
                : global::Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetSchema(entityType);

            global::Microsoft.EntityFrameworkCore.RelationalEntityTypeBuilderExtensions.ToTable(entityType.Builder, tableName, schemaName);
        }
    }

    /// <summary>
    /// The table name <paramref name="typeName"/> gets under <paramref name="naming"/>, with <paramref name="pluralize"/>
    /// giving the plural of irregular last words (it returns <see langword="null"/> for the English rules).
    /// </summary>
    public static string TableName(string typeName, TableNamingAttribute naming, global::System.Func<string, string?>? pluralize = null)
    {
        if (naming is null) throw new global::System.ArgumentNullException(nameof(naming));

        var tick = typeName.IndexOf('`');
        if (tick >= 0) typeName = typeName.Substring(0, tick);

        string result;
        if (naming.Plural)
        {
            if (pluralize is not null)
            {
                var words = Words(typeName);
                var last = words[words.Count - 1];
                words[words.Count - 1] = pluralize(last) ?? global::Humanizer.InflectorExtensions.Pluralize(last, inputIsKnownToBeSingular: false);
                result = string.Concat(words);
            }
            else
            {
                result = global::Humanizer.InflectorExtensions.Pluralize(typeName, inputIsKnownToBeSingular: false);
            }
        }
        else
        {
            result = typeName;
        }

        return naming.SnakeCase
            ? global::Humanizer.InflectorExtensions.Underscore(result)
            : result;
    }

    private static bool Overrides(global::Microsoft.EntityFrameworkCore.Metadata.ConfigurationSource? source) =>
        source is global::Microsoft.EntityFrameworkCore.Metadata.ConfigurationSource.Explicit
            or global::Microsoft.EntityFrameworkCore.Metadata.ConfigurationSource.DataAnnotation;

    private static string? SchemaFor(global::System.Type clrType)
    {
        if (global::System.Attribute.GetCustomAttribute(clrType, typeof(DatabaseSchemaAttribute), inherit: false) is DatabaseSchemaAttribute own)
            return own.Schema;

        var ns = clrType.Namespace ?? string.Empty;
        string? bestSchema = null;
        var bestLength = -1;
        var bestFromExplicit = false;

        foreach (DatabaseSchemaAttribute candidate in global::System.Attribute.GetCustomAttributes(clrType.Assembly, typeof(DatabaseSchemaAttribute)))
        {
            if (candidate.Namespace is not { Length: > 0 } scope) continue;
            if (ns != scope && !ns.StartsWith(scope + ".", global::System.StringComparison.Ordinal)) continue;
            if (scope.Length > bestLength || (scope.Length == bestLength && !bestFromExplicit))
            {
                bestSchema = candidate.Schema;
                bestLength = scope.Length;
                bestFromExplicit = true;
            }
        }

        foreach (ModuleAttribute candidate in global::System.Attribute.GetCustomAttributes(clrType.Assembly, typeof(ModuleAttribute)))
        {
            if (candidate.Schema is not { Length: > 0 } schema) continue;
            if (candidate.Namespace is not { Length: > 0 } scope) continue;
            if (ns != scope && !ns.StartsWith(scope + ".", global::System.StringComparison.Ordinal)) continue;
            if (scope.Length > bestLength)
            {
                bestSchema = schema;
                bestLength = scope.Length;
                bestFromExplicit = false;
            }
        }

        return bestSchema;
    }

    private static global::System.Collections.Generic.List<string> Words(string name)
    {
        var words = new global::System.Collections.Generic.List<string>();
        var start = 0;
        for (var i = 1; i < name.Length; i++)
        {
            var boundary = char.IsUpper(name[i]) &&
                           (char.IsLower(name[i - 1]) || char.IsDigit(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1])));
            if (!boundary) continue;
            words.Add(name.Substring(start, i - start));
            start = i;
        }

        words.Add(name.Substring(start));
        return words;
    }
}
