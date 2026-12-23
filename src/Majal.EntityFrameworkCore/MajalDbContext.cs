using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using Humanizer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.DependencyInjection;

namespace Majal;

/// <summary>Stores the aggregates of these modules, and of the modules they depend on, in this context.</summary>
public sealed class IncludeAttribute<TModule> : IncludeAttribute
    where TModule : IModule
{
    internal override void AddTo(ModuleSet modules) => modules.Add<TModule>();
}

/// <inheritdoc cref="IncludeAttribute{TModule}"/>
public sealed class IncludeAttribute<TModule1, TModule2> : IncludeAttribute
    where TModule1 : IModule
    where TModule2 : IModule
{
    internal override void AddTo(ModuleSet modules)
    {
        modules.Add<TModule1>();
        modules.Add<TModule2>();
    }
}

/// <inheritdoc cref="IncludeAttribute{TModule}"/>
public sealed class IncludeAttribute<TModule1, TModule2, TModule3> : IncludeAttribute
    where TModule1 : IModule
    where TModule2 : IModule
    where TModule3 : IModule
{
    internal override void AddTo(ModuleSet modules)
    {
        modules.Add<TModule1>();
        modules.Add<TModule2>();
        modules.Add<TModule3>();
    }
}

/// <inheritdoc cref="IncludeAttribute{TModule}"/>
public sealed class IncludeAttribute<TModule1, TModule2, TModule3, TModule4> : IncludeAttribute
    where TModule1 : IModule
    where TModule2 : IModule
    where TModule3 : IModule
    where TModule4 : IModule
{
    internal override void AddTo(ModuleSet modules)
    {
        modules.Add<TModule1>();
        modules.Add<TModule2>();
        modules.Add<TModule3>();
        modules.Add<TModule4>();
    }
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
    static MajalDbContext() => RowQueries.Hidden = new HiddenRows();

    private readonly IServiceProvider? _services = options.FindExtension<CoreOptionsExtension>()?.ApplicationServiceProvider;

    private IServiceProvider Services => _services
        ?? throw new InvalidOperationException($"{GetType().Name} was not created by AddMajal, so it does not know its caller.");

    private bool IsSqlite => Database.ProviderName?.EndsWith(".Sqlite", StringComparison.Ordinal) == true;

    private bool IsNpgsql => Database.ProviderName?.StartsWith("Npgsql", StringComparison.Ordinal) == true;

    /// <summary>For the query filters, which read it from the context they run in.</summary>
    internal bool SeesAll<TKey>()
        where TKey : notnull =>
        Services.GetRequiredService<ICaller>().IsSystem || ScopeOf<TKey>().IsAll;

    internal IReadOnlyList<TKey> ScopeKeys<TKey>()
        where TKey : notnull =>
        SeesAll<TKey>() ? [] : ScopeOf<TKey>().Keys;

    private Scope<TKey> ScopeOf<TKey>()
        where TKey : notnull =>
        (Services.GetService<IScope<TKey>>()
            ?? throw new InvalidOperationException($"Register an IScope<{typeof(TKey).Name}> that says which {typeof(TKey).Name} the caller may see.")).Current;

    private readonly List<(string Name, object Row, Func<CancellationToken, Task<bool>> IsStored)> _added = [];

    /// <summary>Remembers a new aggregate, and how to look for another with its id.</summary>
    internal void Added(string name, object row, Func<CancellationToken, Task<bool>> isStored) => _added.Add((name, row, isStored));

    /// <summary>
    /// What a failed save means to the caller, if anything: somebody else changed the aggregate, made one with the same id, or
    /// has what only one may have.
    /// </summary>
    internal async Task<Refused?> RefusalOfAsync(DbUpdateException exception, CancellationToken cancellationToken)
    {
        if (exception is DbUpdateConcurrencyException) return SliceContext.Changed;
        foreach (var (name, row, isStored) in _added)
        {
            if (Entry(row).State == EntityState.Added && await isStored(cancellationToken)) return SliceContext.Exists(name);
        }

        if (await UniqueRules.FindTakenAsync(this, cancellationToken) is not { } taken) return null;
        if (_services?.GetService<SliceRun>() is { IsFinishing: true } run) run.IsTaken = true;
        return SliceContext.Exists(taken);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        Audit();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        Audit();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>Every save of an aggregate changes its version, so its row is always among the changed ones.</summary>
    internal void Audit()
    {
        var changed = ChangeTracker.Entries<IAuditedRow>().Where(e => e.State is EntityState.Added or EntityState.Modified).ToList();
        if (changed.Count == 0) return;
        var now = Services.GetRequiredService<TimeProvider>().GetUtcNow();
        var by = Services.GetRequiredService<ICaller>().Id;
        foreach (var row in changed)
        {
            if (row.State == EntityState.Added)
            {
                row.Property(r => r.CreatedAt).CurrentValue = now;
                row.Property(r => r.CreatedBy).CurrentValue = by;
            }

            row.Property(r => r.UpdatedAt).CurrentValue = now;
            row.Property(r => r.UpdatedBy).CurrentValue = by;
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // PostgreSQL stores moments in UTC and refuses others; SQLite can only sort and compare them as texts.
        if (IsSqlite) configurationBuilder.Properties<DateTimeOffset>().HaveConversion<SortableMomentConverter>();
        else configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcMomentConverter>();
        ModuleSet.Of(GetType()).Accept(new ConventionShape(configurationBuilder));
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        // Most contexts need no configurations of their own, so finding none is fine.
        // The rows of entities are only read through their aggregate, whose filters then count for them too.
        optionsBuilder.ConfigureWarnings(w => w.Ignore(CoreEventId.NoEntityTypeConfigurationsWarning, CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning));
        ((IDbContextOptionsBuilderInfrastructure)optionsBuilder).AddOrUpdateExtension(new MajalExtension());
    }

    /// <summary>Maps the rows. Call it first when overriding, so that your configuration wins.</summary>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ModuleSet.Of(GetType()).Accept(new RowMapping(modelBuilder, this));
        modelBuilder.ApplyConfigurationsFromAssembly(GetType().Assembly);
    }

    /// <summary>Registers the converters of value types and the composites, before the model is built.</summary>
    private sealed class ConventionShape(ModelConfigurationBuilder configuration) : IModuleVisitor, IRowShape
    {
        private readonly HashSet<Type> _seen = [];

        void IModuleVisitor.Aggregate<TAggregate, TId, TRow>() => TAggregate.Describe(this);

        void IRowShape.Entities<TEntity, TId, TRow>(string property, bool isLoaded) => TEntity.Describe(this);

        void IRowShape.ValueObject<TSelf, TValue>()
        {
            if (_seen.Add(typeof(TSelf))) configuration.Properties<TSelf>().HaveConversion<ValueObjectConverter<TSelf, TValue>>();
        }

        void IRowShape.Composite<T>()
        {
            if (_seen.Add(typeof(T))) configuration.ComplexProperties<T>();
        }

        void IRowShape.Json<T>()
        {
            if (_seen.Add(typeof(T))) configuration.Properties<T>().HaveConversion<StoredJsonConverter<T>>();
        }
    }

    private sealed class RowMapping(ModelBuilder model, MajalDbContext db) : IModuleVisitor
    {
        private readonly ModelBuilder _model = model;

        private string? _schema;

        void IModuleVisitor.Module<TModule>() => _schema = TModule.Name;

        void IModuleVisitor.Aggregate<TAggregate, TId, TRow>()
        {
            var row = _model.Entity<TRow>();
            row.HasKey("Id");
            row.Property("Id").ValueGeneratedNever().HasColumnName("id");
            row.Property(r => r.State).HasMaxLength(64);
            row.Property(r => r.Version).IsConcurrencyToken();

            var shape = new RowShape<TRow>(row);
            TAggregate.Describe(shape);
            TAggregate.Describe(new Children<TId, TRow>(this, row, TAggregate.Name));
            TAggregate.Describe(new Filters<TRow>(row, db));
            NameColumns(row);

            var (table, schema) = TableOf(TAggregate.Name.Pluralize(inputIsKnownToBeSingular: false));
            row.ToTable(table, schema, t => t.HasCheckConstraint($"ck_{table}_state", shape.Check()));
        }

        private (string Table, string? Schema) TableOf(string name) => db.IsSqlite ? ($"{_schema}_{name}", null) : (name, _schema);

        private void NameColumns<TRow>(EntityTypeBuilder<TRow> row)
            where TRow : class
        {
            foreach (var composite in row.Metadata.GetComplexProperties().Where(IsAmbiguous).ToList())
                row.ComplexProperty(composite.ClrType, composite.Name).HasDiscriminator("Exists", typeof(bool)).HasValue(true);
            foreach (var property in row.Metadata.GetProperties().ToList())
            {
                property.SetColumnName(Snake(property.Name));
                if (db.IsNpgsql && property.GetProviderClrType() is null && IsStoredJson(property)) property.SetColumnType("jsonb");
                if (property.GetElementType() is { ClrType: var element } items && element == typeof(DateTimeOffset))
                    items.SetValueConverter(db.IsSqlite ? new SortableMomentConverter() : new UtcMomentConverter());
            }

            foreach (var composite in row.Metadata.GetComplexProperties().Where(c => !c.IsCollection).ToList()) NameColumns(composite, Snake(composite.Name));
        }

        private static bool IsStoredJson(IMutableProperty property) =>
            property.GetValueConverter()?.GetType() is { IsGenericType: true } converter && converter.GetGenericTypeDefinition() == typeof(StoredJsonConverter<>);

        /// <summary>When every part is optional, the columns alone do not tell an empty value from none.</summary>
        private static bool IsAmbiguous(IMutableComplexProperty composite) =>
            composite is { IsCollection: false, IsNullable: true } && composite.ComplexType.GetProperties().All(p => p.IsNullable);

        private static void NameColumns(IMutableComplexProperty composite, string prefix)
        {
            foreach (var property in composite.ComplexType.GetProperties().ToList()) property.SetColumnName($"{prefix}_{Snake(property.Name)}");
        }

        /// <summary>
        /// A table for each kind of entity. Its key starts with the aggregate's id, so an entity's id only has to be unique
        /// among its own, and the rows of one aggregate lie together.
        /// </summary>
        private sealed class Children<TParentId, TParent>(RowMapping mapping, EntityTypeBuilder<TParent> parent, string aggregate) : IRowShape
            where TParentId : notnull
            where TParent : class
        {
            void IRowShape.Entities<TEntity, TId, TRow>(string property, bool isLoaded)
            {
                var row = mapping._model.Entity<TRow>();
                row.Property<TParentId>("ParentId").ValueGeneratedNever();
                row.Property("Id").ValueGeneratedNever();
                row.HasKey("ParentId", "Id");
                parent.HasMany<TRow>(property).WithOne().HasForeignKey("ParentId").IsRequired().OnDelete(DeleteBehavior.Cascade);
                if (isLoaded) parent.Navigation(property).AutoInclude();
                TEntity.Describe(new RowShape<TRow>(row));
                mapping.NameColumns(row);
                var (table, schema) = mapping.TableOf($"{aggregate}_{Snake(property)}");
                row.ToTable(table, schema);
            }
        }
    }

    private sealed class Filters<TRow>(EntityTypeBuilder<TRow> row, MajalDbContext db) : IRowShape
        where TRow : class, IRow
    {
        private readonly List<string> _hidden = [];

        void IRowShape.Hidden(string name)
        {
            _hidden.Add(name);
            var parameter = Expression.Parameter(typeof(TRow), "row");
            var shown = _hidden.Select(state => Expression.NotEqual(Expression.Property(parameter, nameof(IRow.State)), Expression.Constant(state))).Aggregate(Expression.AndAlso);
            row.HasQueryFilter(MajalFilters.Hidden, Expression.Lambda<Func<TRow, bool>>(shown, parameter));
        }

        private Expression<Func<TRow, bool>>? _scope;

        void IRowShape.ScopeKey<TKey>(string property)
        {
            var filter = ScopeKey<TKey>.Filter<TRow>(db, property);
            // Several keys have to be right at once.
            _scope = _scope is null ? filter : Expression.Lambda<Func<TRow, bool>>(
                Expression.AndAlso(_scope.Body, new Rename(filter.Parameters[0], _scope.Parameters[0]).Visit(filter.Body)), _scope.Parameters);
            row.HasQueryFilter(MajalFilters.Scope, _scope);
        }
    }

    private sealed class RowShape<TRow>(EntityTypeBuilder<TRow> row) : IRowShape
        where TRow : class
    {
        private readonly List<(string Name, string[] Required)> _states = [];

        void IRowShape.State(string name, params string[] requiredColumns) => _states.Add((name, requiredColumns));

        void IRowShape.Unique(string[] properties, string[] states)
        {
            var index = row.HasIndex(properties).IsUnique();
            if (states.Length > 0) index.HasFilter($"\"state\" IN ({string.Join(", ", states.Select(Literal))})");
        }

        private static string Literal(string text) => $"'{text.Replace("'", "''")}'";

        void IRowShape.CompositeList<T>(string property) => row.ComplexCollection<List<T>, T>(property, list => list.ToJson(Snake(property)));

        void IRowShape.ValueObjectList<TSelf, TValue>(string property) =>
            row.PrimitiveCollection<List<TSelf>>(property).ElementType().HasConversion(typeof(ValueObjectConverter<TSelf, TValue>));

        /// <summary>The state is a known one, and the columns it needs have a value.</summary>
        public string Check() => string.Join(" OR ", _states.Select(state =>
            $"(\"state\" = {Literal(state.Name)}{string.Concat(state.Required.SelectMany(ColumnsOf).Select(c => $" AND \"{c}\" IS NOT NULL"))})"));

        private IEnumerable<string> ColumnsOf(string property)
        {
            if (row.Metadata.FindComplexProperty(property) is not { } composite) return [Snake(property)];
            return composite.IsCollection
                ? [Snake(property)]
                : composite.ComplexType.GetProperties().Where(p => !p.IsNullable).Select(p => $"{Snake(property)}_{Snake(p.Name)}");
        }
    }

    internal static string Snake(string name) => name.Underscore();
}

/// <summary>Puts one expression's parameter in the place of another's, to join them.</summary>
internal sealed class Rename(ParameterExpression from, Expression to) : ExpressionVisitor
{
    protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
}

internal sealed class UtcMomentConverter() : ValueConverter<DateTimeOffset, DateTimeOffset>(v => v.ToUniversalTime(), v => v);

internal sealed class SortableMomentConverter() : ValueConverter<DateTimeOffset, string>(
    v => v.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.fffffff'+00:00'", CultureInfo.InvariantCulture),
    v => DateTimeOffset.Parse(v, CultureInfo.InvariantCulture));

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
