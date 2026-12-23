using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Update;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Majal;

/// <summary>
/// Translates <c>.Value</c> of a value object, so queries can sum, compare and search what is inside. The column holds
/// just that value, so it is the same column read as the inner type, and indexes on it still work.
/// </summary>
internal sealed class ValueTranslator(IRelationalTypeMappingSource mappings, ISqlExpressionFactory sql) : IMemberTranslator, IMemberTranslatorPlugin
{
    public IEnumerable<IMemberTranslator> Translators => [this];

    public SqlExpression? Translate(SqlExpression? instance, MemberInfo member, Type returnType, IDiagnosticsLogger<DbLoggerCategory.Query> logger)
    {
        if (instance is null || member.Name != "Value" || member.DeclaringType is not { } type || !IsValueObject(type, returnType)) return null;
        var mapping = instance.TypeMapping?.StoreType is { } store ? mappings.FindMapping(returnType, store) : mappings.FindMapping(returnType);
        return instance switch
        {
            ColumnExpression column => new ColumnExpression(column.Name, column.TableAlias, returnType, mapping, column.IsNullable),
            JsonScalarExpression json => new JsonScalarExpression(json.Json, json.Path, returnType, mapping, json.IsNullable),
            _ => sql.Convert(instance, returnType, mapping),
        };
    }

    private static bool IsValueObject(Type type, Type value) => type.GetInterfaces().Any(i =>
        i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IValueObject<,>) && i.GenericTypeArguments[1] == value);
}

/// <summary>Adds the translator and the order of updates to the services EF Core keeps for itself.</summary>
internal sealed class MajalExtension : IDbContextOptionsExtension
{
    public DbContextOptionsExtensionInfo Info => field ??= new ExtensionInfo(this);

    public void ApplyServices(IServiceCollection services) => services.AddScoped<IMemberTranslatorPlugin, ValueTranslator>()
        .Replace(ServiceDescriptor.Singleton<IComparer<IReadOnlyModificationCommand>, UpdateOrder>());

    public void Validate(IDbContextOptions options)
    {
    }

    private sealed class ExtensionInfo(IDbContextOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
    {
        public override bool IsDatabaseProvider => false;

        public override string LogFragment => "";

        public override int GetServiceProviderHashCode() => 0;

        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo;

        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo)
        {
        }
    }
}
