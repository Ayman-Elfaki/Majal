namespace Majal;

#nullable enable

/// <summary>Base DbContext that applies Majal's conventions and interceptors with a translatable locale.</summary>
public abstract partial class MajalDbContext<TLocale> : Microsoft.EntityFrameworkCore.DbContext, ITranslatableDbContext<TLocale>, IMajalServicesContext, IMajalReadOnlyContext, IMajalUnitOfWork, IMajalClockContext
{
    /// <summary>Initializes a new instance of the <see cref="MajalDbContext{TLocale}"/> class.</summary>
    protected MajalDbContext()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="MajalDbContext{TLocale}"/> class.</summary>
    /// <param name="options">The EF Core options for the context.</param>
    protected MajalDbContext(Microsoft.EntityFrameworkCore.DbContextOptions options)
        : base(ReadOnlyAware(options))
    {
        _defaultTracking = TrackingOf(options);
        _applicationServices = ApplicationServicesOf(options);
        StartReadOnlyIfHinted();
        MajalContextGuard.Track(this, _applicationServices);
    }

    /// <summary>Initializes a new instance of the <see cref="MajalDbContext{TLocale}"/> class.</summary>
    /// <param name="options">The EF Core options for the context.</param>
    /// <param name="locale">The current locale used for translatable entity filtering.</param>
    protected MajalDbContext(Microsoft.EntityFrameworkCore.DbContextOptions options, TLocale locale)
        : base(ReadOnlyAware(options))
    {
        Locale = locale;
        _defaultTracking = TrackingOf(options);
        _applicationServices = ApplicationServicesOf(options);
        StartReadOnlyIfHinted();
        MajalContextGuard.Track(this, _applicationServices);
    }

    /// <summary>Gets or sets the current locale used when applying translatable query filters.</summary>
    public virtual TLocale Locale { get; set; } = default!;

    /// <summary>
    /// Gets or sets the service provider of the current scope, which domain event reactions and the cache invalidator
    /// are resolved from. Leave it unset with <c>AddDbContext</c>; set it for pooled contexts (whose own provider is
    /// the root one) and for contexts created with <see langword="new"/>.
    /// </summary>
    public global::System.IServiceProvider? Services
    {
        get => _servicesLease == ContextId.Lease ? _services : null;
        set
        {
            _services = value;
            _servicesLease = ContextId.Lease;
            ApplyReadOnlyHint(value);
            MajalContextGuard.Track(this, value);
        }
    }

    private global::System.IServiceProvider? _services;
    private int? _servicesLease;
    private readonly global::System.IServiceProvider? _applicationServices;
    private bool _isReadOnly;
    private int? _readOnlyLease;
    private readonly Microsoft.EntityFrameworkCore.QueryTrackingBehavior _defaultTracking = Microsoft.EntityFrameworkCore.QueryTrackingBehavior.TrackAll;

    /// <summary>
    /// Gets or sets whether the context only reads: its queries don't track what they load, and <c>SaveChanges</c>
    /// throws a <see cref="MajalReadOnlyException"/>. It starts as the scope's <see cref="IMajalReadOnlyHint"/> says
    /// (read when the context is created with <c>AddDbContext</c>, or when <see cref="Services"/> is set), and is
    /// <see langword="false"/> without one.
    /// </summary>
    /// <remarks>
    /// A pooled context gets a new lease when it leaves the pool, which ends any read-only state from the previous lease.
    /// </remarks>
    public bool IsReadOnly
    {
        get => _isReadOnly && _readOnlyLease == ContextId.Lease;
        set
        {
            if (IsReadOnly == value) return;
            _readOnlyLease = ContextId.Lease;
            if (value)
            {
                _isReadOnly = true;
                ChangeTracker.QueryTrackingBehavior = Microsoft.EntityFrameworkCore.QueryTrackingBehavior.NoTracking;
            }
            else
            {
                _isReadOnly = false;
                ChangeTracker.QueryTrackingBehavior = _defaultTracking;
            }
        }
    }

    // The constructor can't touch ChangeTracker: that builds the model before the derived constructor's body has run.
    // A read-only scope gets options that don't track by default instead.
    private static Microsoft.EntityFrameworkCore.DbContextOptions ReadOnlyAware(Microsoft.EntityFrameworkCore.DbContextOptions options)
    {
        if (MajalReadOnly.HintFrom(ApplicationServicesOf(options)) != true) return options;

        var core = options.FindExtension<Microsoft.EntityFrameworkCore.Infrastructure.CoreOptionsExtension>();
        if (core is null || core.QueryTrackingBehavior == Microsoft.EntityFrameworkCore.QueryTrackingBehavior.NoTracking) return options;
        return options.WithExtension(core.WithQueryTrackingBehavior(Microsoft.EntityFrameworkCore.QueryTrackingBehavior.NoTracking));
    }

    private static Microsoft.EntityFrameworkCore.QueryTrackingBehavior TrackingOf(Microsoft.EntityFrameworkCore.DbContextOptions? options) =>
        options?.FindExtension<Microsoft.EntityFrameworkCore.Infrastructure.CoreOptionsExtension>()?.QueryTrackingBehavior
        ?? Microsoft.EntityFrameworkCore.QueryTrackingBehavior.TrackAll;

    private void StartReadOnlyIfHinted()
    {
        if (MajalReadOnly.HintFrom(_applicationServices) != true) return;

        _isReadOnly = true;
        _readOnlyLease = ContextId.Lease;
    }

    private void ApplyReadOnlyHint(global::System.IServiceProvider? services)
    {
        if (MajalReadOnly.HintFrom(services) is { } readOnly) IsReadOnly = readOnly;
    }

    private static global::System.IServiceProvider? ApplicationServicesOf(Microsoft.EntityFrameworkCore.DbContextOptions options) =>
        options?.FindExtension<Microsoft.EntityFrameworkCore.Infrastructure.CoreOptionsExtension>()?.ApplicationServiceProvider;

    /// <summary>
    /// Gets the clock used to stamp audit and deletion times. Resolves <see cref="global::System.TimeProvider"/> from
    /// <see cref="Services"/> or the application service provider when registered, falling back to
    /// <see cref="global::System.TimeProvider.System"/>. Override it to supply a custom clock.
    /// </summary>
    protected virtual global::System.TimeProvider TimeProvider =>
        ((Services ?? _applicationServices)?.GetService(typeof(global::System.TimeProvider)) as global::System.TimeProvider)
        ?? global::System.TimeProvider.System;

    global::System.TimeProvider IMajalClockContext.Clock => TimeProvider;

    /// <inheritdoc />
    void IMajalUnitOfWork.AfterCommit(global::System.Func<global::System.Threading.CancellationToken, global::System.Threading.Tasks.Task> action) =>
        this.AfterCommit(action);

    /// <inheritdoc />
    protected override void ConfigureConventions(Microsoft.EntityFrameworkCore.ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.UseMajalInternal(this, options =>
        {
            ConfigureMajal(options);
            if (options.Uses(MajalConventions.TranslationFilter))
                configurationBuilder.UseMajalTranslatables(this);
        }, includeTranslatableReflection: false);
    }

    /// <summary>
    /// Chooses which of Majal's conventions the model uses, and their options. Every convention is on unless turned
    /// off here: <c>options.Conventions &amp;= ~MajalConventions.EnumsAsNames;</c>
    /// </summary>
    /// <param name="options">The options to change.</param>
    protected virtual void ConfigureMajal(MajalConventionOptions options)
    {
    }

    /// <inheritdoc />
    protected override void OnConfiguring(Microsoft.EntityFrameworkCore.DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        if (optionsBuilder.Options.FindExtension<MajalDbContextOptionsExtension>() is null)
            optionsBuilder.AddMajalInterceptors();
    }
}

/// <summary>Convenience DbContext for string-based locales.</summary>
public class MajalDbContext : MajalDbContext<string>
{
    /// <summary>Initializes a new instance of the <see cref="MajalDbContext"/> class.</summary>
    public MajalDbContext()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="MajalDbContext"/> class.</summary>
    /// <param name="options">The EF Core options for the context.</param>
    /// <param name="locale">The current locale used for translatable entity filtering.</param>
    public MajalDbContext(Microsoft.EntityFrameworkCore.DbContextOptions options, string locale = "en-US")
        : base(options, locale)
    {
    }
}

/// <summary>Registers the Majal conventions and interceptors on an EF Core DbContext.</summary>
public static class MajalEfCoreExtensions
{
    /// <summary>
    /// Adds Majal's interceptors to the EF Core options, in order: <see cref="MajalDomainEventInterceptor"/> (domain
    /// event reactions), <see cref="MajalSaveChangesInterceptor"/> (soft deletes, audit times, versions) and
    /// <see cref="MajalCacheInvalidationInterceptor"/> (cache tags after commit) and <see cref="MajalAfterCommitInterceptor"/>
    /// (<c>AfterCommit</c> actions). Reactions and the cache invalidator
    /// are resolved from the context's application service provider. Calling it again is a no-op, so with
    /// <c>AddDbContextPool</c> call it in the pool's options (the clock given there then replaces the context's
    /// <c>TimeProvider</c>).
    /// </summary>
    /// <param name="optionsBuilder">The options builder to configure.</param>
    /// <param name="timeProvider">The clock for audit and deletion times; the system clock when <see langword="null"/>.</param>
    /// <returns>The same options builder instance.</returns>
    public static Microsoft.EntityFrameworkCore.DbContextOptionsBuilder AddMajalInterceptors(this Microsoft.EntityFrameworkCore.DbContextOptionsBuilder optionsBuilder, global::System.TimeProvider? timeProvider = null)
    {
        if (optionsBuilder is null)
            throw new System.ArgumentNullException(nameof(optionsBuilder));

        // Registering twice would run every rule twice (a version would grow by two), and a pooled context must not
        // change its options in OnConfiguring, so a second call is a no-op.
        var core = optionsBuilder.Options.FindExtension<Microsoft.EntityFrameworkCore.Infrastructure.CoreOptionsExtension>();
        if (core?.Interceptors is { } existing && global::System.Linq.Enumerable.Any(existing, i => i is MajalSaveChangesInterceptor))
            return optionsBuilder;

        optionsBuilder.AddInterceptors(
            new MajalDomainEventInterceptor(),
            new MajalSaveChangesInterceptor(timeProvider),
            new MajalCacheInvalidationInterceptor(),
            new MajalAfterCommitInterceptor());
        return optionsBuilder;
    }

    /// <summary>
    /// Applies the Majal conventions <paramref name="configure"/> keeps (every one by default) to any context: the model
    /// conventions, enums stored as names, declared string lengths, value object and timeline conversions,
    /// soft-delete-aware unique indexes, and the soft-delete, scope and locale query filters. The scope filter needs an
    /// <see cref="IScopedDbContext{TKey}"/> and the locale filter an <see cref="ITranslatableDbContext{TLocale}"/> as
    /// <paramref name="dbContext"/>, so both are left out without one. <see cref="MajalDbContext{TLocale}"/> calls it for you.
    /// <code>
    /// protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
    ///     configurationBuilder.UseMajal(this, majal => majal.Conventions &amp;= ~MajalConventions.EnumsAsNames);
    /// </code>
    /// </summary>
    /// <param name="configurationBuilder">The EF Core model configuration builder.</param>
    /// <param name="dbContext">The context being configured, for its scope and locale filters.</param>
    /// <param name="configure">Turns conventions off and sets their options.</param>
    /// <returns>The same configuration builder instance.</returns>
    public static Microsoft.EntityFrameworkCore.ModelConfigurationBuilder UseMajal(
        this Microsoft.EntityFrameworkCore.ModelConfigurationBuilder configurationBuilder,
        Microsoft.EntityFrameworkCore.DbContext? dbContext = null,
        global::System.Action<MajalConventionOptions>? configure = null) =>
        UseMajalInternal(configurationBuilder, dbContext, configure, includeTranslatableReflection: true);

    internal static Microsoft.EntityFrameworkCore.ModelConfigurationBuilder UseMajalInternal(
        this Microsoft.EntityFrameworkCore.ModelConfigurationBuilder configurationBuilder,
        Microsoft.EntityFrameworkCore.DbContext? dbContext,
        global::System.Action<MajalConventionOptions>? configure,
        bool includeTranslatableReflection)
    {
        if (configurationBuilder is null)
            throw new System.ArgumentNullException(nameof(configurationBuilder));

        var options = new MajalConventionOptions();
        if (dbContext is not null)
        {
            var extension = ((global::Microsoft.EntityFrameworkCore.Infrastructure.IInfrastructure<global::System.IServiceProvider>)dbContext)
                .Instance.GetService(typeof(global::Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptions))
                is global::Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptions contextOptions
                ? contextOptions.FindExtension<MajalDbContextOptionsExtension>()
                : null;
            extension?.Options.ApplyConventionDefaults(options);
            extension?.Options.ConfigureConventions?.Invoke(options);
        }

        configure?.Invoke(options);
        Apply(configurationBuilder, options, dbContext, includeTranslatableReflection);

        if (dbContext is not null && MajalApplicationServices.Of(dbContext) is { } appServices)
        {
            var contributors = (global::System.Collections.Generic.IEnumerable<IMajalModelContributor>?)
                appServices.GetService(typeof(global::System.Collections.Generic.IEnumerable<IMajalModelContributor>));
            if (contributors is not null)
            {
                foreach (var contributor in contributors)
                    contributor.ConfigureConventions(configurationBuilder, appServices);
            }
        }

        return configurationBuilder;
    }

    /// <summary>
    /// Adds the <see cref="MajalQueryFilters.Translation"/> filter for an <see cref="ITranslatableDbContext{TLocale}"/>
    /// without reflection. <see cref="MajalDbContext{TLocale}"/> calls it automatically.
    /// </summary>
    public static Microsoft.EntityFrameworkCore.ModelConfigurationBuilder UseMajalTranslatables<TLocale>(
        this Microsoft.EntityFrameworkCore.ModelConfigurationBuilder configurationBuilder,
        ITranslatableDbContext<TLocale> dbContext)
    {
        if (configurationBuilder is null)
            throw new System.ArgumentNullException(nameof(configurationBuilder));
        if (dbContext is null)
            throw new System.ArgumentNullException(nameof(dbContext));

        configurationBuilder.Conventions.Add(_ => new TranslatableFilterConvention<TLocale>(dbContext));
        return configurationBuilder;
    }

    private static void Apply(
        Microsoft.EntityFrameworkCore.ModelConfigurationBuilder configurationBuilder,
        MajalConventionOptions options,
        Microsoft.EntityFrameworkCore.DbContext? dbContext,
        bool includeTranslatableReflection)
    {
        if (options.Uses(MajalConventions.ValueConversions))
        {
            configurationBuilder.Properties<global::System.Collections.Generic.IReadOnlyList<TimelineEntry>>()
                .HaveConversion<MajalJsonConverter<global::System.Collections.Generic.IReadOnlyList<TimelineEntry>>, MajalJsonComparer<global::System.Collections.Generic.IReadOnlyList<TimelineEntry>>>();
        }

        var versionToken = options.Uses(MajalConventions.VersionToken);
        if (options.Uses(MajalConventions.Model) || versionToken)
        {
            var model = options.Uses(MajalConventions.Model);
            configurationBuilder.Conventions.Add(_ => model ? new MajalModelConvention(versionToken) : MajalModelConvention.VersionOnly());
        }

        if (options.Uses(MajalConventions.EnumsAsNames))
            configurationBuilder.Conventions.Add(_ => new EnumStorageConvention());
        if (options.Uses(MajalConventions.LocalizedValues))
            configurationBuilder.Conventions.Add(_ => new LocalizedValueConvention());
        if (options.Uses(MajalConventions.EncapsulatedCollections))
            configurationBuilder.Conventions.Add(_ => new EncapsulatedCollectionConvention(options.Collections));
        if (options.Uses(MajalConventions.DeclaredMaxLengths))
            configurationBuilder.Conventions.Add(_ => new DeclaredMaxLengthConvention());
        if (options.Uses(MajalConventions.InferredIndexes))
            configurationBuilder.Conventions.Add(_ => new InferredIndexConvention(options.Indexes));
        if (options.Uses(MajalConventions.TableNaming))
            configurationBuilder.Conventions.Add(_ => new TableNamingConvention(options.Tables));
        if (options.Uses(MajalConventions.Settings))
            configurationBuilder.Conventions.Add(_ => new SettingsConvention(options.Settings));
        if (options.Uses(MajalConventions.SoftDeleteFilter))
            configurationBuilder.Conventions.Add(_ => new SoftDeleteFilterConvention());
        if (options.Uses(MajalConventions.SoftDeleteUniqueIndexes))
            configurationBuilder.Conventions.Add(services => new SoftDeleteUniqueIndexConvention(services));
#if NET11_0_OR_GREATER
        if (options.Uses(MajalConventions.Unions))
            configurationBuilder.Conventions.Add(_ => new UnionConvention(options.Unions));
#endif
        if (options.Uses(MajalConventions.ScopeFilters) && dbContext is not null)
        {
            foreach (var scopeConvention in MajalScopes.ConventionsFor(dbContext))
                configurationBuilder.Conventions.Add(_ => scopeConvention);
        }

        if (includeTranslatableReflection && options.Uses(MajalConventions.TranslationFilter) && dbContext is not null)
        {
            foreach (var contract in dbContext.GetType().GetInterfaces())
            {
                if (!contract.IsGenericType || contract.GetGenericTypeDefinition() != typeof(ITranslatableDbContext<>))
                    continue;

                var conventionType = typeof(TranslatableFilterConvention<>).MakeGenericType(contract.GetGenericArguments());
                var convention = (global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IConvention)
                    global::System.Activator.CreateInstance(conventionType, dbContext)!;
                configurationBuilder.Conventions.Add(_ => convention);
            }
        }
    }
}
