using System.Reflection;
using Humanizer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Majal;

/// <summary>Stores the aggregates of <typeparamref name="TModule"/>, and of the modules it depends on, in this context.</summary>
public sealed class IncludeAttribute<TModule> : IncludeAttribute
    where TModule : IModule
{
    internal override void AddTo(ModuleSet modules) => modules.Add<TModule>();
}

[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public abstract class IncludeAttribute : Attribute
{
    internal abstract void AddTo(ModuleSet modules);
}

/// <summary>
/// A context that maps the rows of the modules named by its <see cref="IncludeAttribute{TModule}"/>s: a table per aggregate
/// in the module's schema (a prefix on SQLite, which has none), snake case names, and a check constraint that keeps rows in a valid state. Configure indexes
/// and exceptions with an <c>IEntityTypeConfiguration&lt;OrderRow&gt;</c> as usual.
/// </summary>
public abstract class MajalDbContext(DbContextOptions options) : DbContext(options)
{
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        ModuleSet.Of(GetType()).Accept(new ConventionShape(configurationBuilder));

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        // Most contexts need no configurations of their own, so finding none is fine.
        optionsBuilder.ConfigureWarnings(w => w.Ignore(CoreEventId.NoEntityTypeConfigurationsWarning));
        ((IDbContextOptionsBuilderInfrastructure)optionsBuilder).AddOrUpdateExtension(new ValueTranslationExtension());
    }

    /// <summary>Maps the rows. Call it first when overriding, so that your configuration wins.</summary>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ModuleSet.Of(GetType()).Accept(new RowMapping(modelBuilder, hasSchemas: Database.ProviderName?.EndsWith(".Sqlite", StringComparison.Ordinal) != true));
        modelBuilder.ApplyConfigurationsFromAssembly(GetType().Assembly);
    }

    /// <summary>Registers the converters of value types and the composites, before the model is built.</summary>
    private sealed class ConventionShape(ModelConfigurationBuilder configuration) : IModuleVisitor, IRowShape
    {
        private readonly HashSet<Type> _seen = [];

        void IModuleVisitor.Aggregate<TAggregate, TId, TRow>() => TAggregate.Describe(this);

        public void State(string name, params string[] requiredColumns)
        {
        }

        public void ValueObject<TSelf, TValue>()
            where TSelf : IValueObject<TSelf, TValue>
            where TValue : notnull
        {
            if (_seen.Add(typeof(TSelf))) configuration.Properties<TSelf>().HaveConversion<ValueObjectConverter<TSelf, TValue>>();
        }

        public void Composite<T>()
            where T : class
        {
            if (_seen.Add(typeof(T))) configuration.ComplexProperties<T>();
        }

        public void CompositeList<T>(string property)
            where T : class
        {
        }

        public void ValueObjectList<TSelf, TValue>(string property)
            where TSelf : IValueObject<TSelf, TValue>
            where TValue : notnull
        {
        }
    }

    private sealed class RowMapping(ModelBuilder model, bool hasSchemas) : IModuleVisitor
    {
        private string? _schema;

        void IModuleVisitor.Module<TModule>() => _schema = TModule.Name;

        void IModuleVisitor.Aggregate<TAggregate, TId, TRow>()
        {
            var row = model.Entity<TRow>();
            row.HasKey("Id");
            row.Property("Id").ValueGeneratedNever().HasColumnName("id");
            row.Property(r => r.State).HasMaxLength(64);
            row.Property(r => r.Version).IsConcurrencyToken();

            var shape = new RowShape<TRow>(row);
            TAggregate.Describe(shape);
            foreach (var composite in row.Metadata.GetComplexProperties().Where(IsAmbiguous).ToList())
                row.ComplexProperty(composite.ClrType, composite.Name).HasDiscriminator("Exists", typeof(bool)).HasValue(true);
            foreach (var property in row.Metadata.GetProperties().ToList()) property.SetColumnName(Snake(property.Name));
            foreach (var composite in row.Metadata.GetComplexProperties().Where(c => !c.IsCollection).ToList()) NameColumns(composite, Snake(composite.Name));

            var table = TAggregate.Name.Pluralize(inputIsKnownToBeSingular: false);
            if (!hasSchemas) table = $"{_schema}_{table}";
            row.ToTable(table, hasSchemas ? _schema : null, t => t.HasCheckConstraint($"ck_{table}_state", shape.Check()));
        }

        /// <summary>When every part is optional, the columns alone do not tell an empty value from none.</summary>
        private static bool IsAmbiguous(IMutableComplexProperty composite) =>
            composite is { IsCollection: false, IsNullable: true } && composite.ComplexType.GetProperties().All(p => p.IsNullable);

        private static void NameColumns(IMutableComplexProperty composite, string prefix)
        {
            foreach (var property in composite.ComplexType.GetProperties().ToList()) property.SetColumnName($"{prefix}_{Snake(property.Name)}");
            foreach (var inner in composite.ComplexType.GetComplexProperties().ToList()) NameColumns(inner, $"{prefix}_{Snake(inner.Name)}");
        }
    }

    private sealed class RowShape<TRow>(EntityTypeBuilder<TRow> row) : IRowShape
        where TRow : class
    {
        private readonly List<(string Name, string[] Required)> _states = [];

        public void State(string name, params string[] requiredColumns) => _states.Add((name, requiredColumns));

        public void ValueObject<TSelf, TValue>()
            where TSelf : IValueObject<TSelf, TValue>
            where TValue : notnull
        {
        }

        public void Composite<T>()
            where T : class
        {
        }

        public void CompositeList<T>(string property)
            where T : class =>
            row.ComplexCollection<List<T>, T>(property, list => list.ToJson(Snake(property)));

        public void ValueObjectList<TSelf, TValue>(string property)
            where TSelf : IValueObject<TSelf, TValue>
            where TValue : notnull =>
            row.PrimitiveCollection<List<TSelf>>(property).ElementType().HasConversion(typeof(ValueObjectConverter<TSelf, TValue>));

        /// <summary>The state is a known one, and the columns it needs have a value.</summary>
        public string Check() => string.Join(" OR ", _states.Select(state =>
            $"(\"state\" = '{state.Name.Replace("'", "''")}'{string.Concat(state.Required.SelectMany(ColumnsOf).Select(c => $" AND \"{c}\" IS NOT NULL"))})"));

        private IEnumerable<string> ColumnsOf(string property)
        {
            if (row.Metadata.FindComplexProperty(property) is not { } composite) return [Snake(property)];
            return composite.IsCollection
                ? [Snake(property)]
                : composite.ComplexType.GetProperties().Where(p => !p.IsNullable).Select(p => p.GetColumnName());
        }
    }

    internal static string Snake(string name) => name.Underscore();
}

/// <summary>The modules of a context type, read once from its attributes.</summary>
internal sealed class ModuleSet
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, ModuleSet> Cache = new();

    private readonly MajalModules _modules = new();

    public static ModuleSet Of(Type context) => Cache.GetOrAdd(context, static type =>
    {
        var set = new ModuleSet();
        foreach (var include in type.GetCustomAttributes<IncludeAttribute>()) include.AddTo(set);
        return set;
    });

    public void Add<TModule>()
        where TModule : IModule =>
        _modules.Add<TModule>();

    public void Accept(IModuleVisitor visitor) => _modules.Accept(visitor);
}

internal sealed class ValueObjectConverter<TSelf, TValue>() : ValueConverter<TSelf, TValue>(v => v.Value, v => Trusted.Of<TSelf, TValue>(v))
    where TSelf : IValueObject<TSelf, TValue>
    where TValue : notnull;

internal static class Trusted
{
    /// <summary>Expression trees cannot call a static abstract member, but they can call this.</summary>
    public static TSelf Of<TSelf, TValue>(TValue value)
        where TSelf : IValueObject<TSelf, TValue>
        where TValue : notnull =>
        TSelf.Trust(value);
}
