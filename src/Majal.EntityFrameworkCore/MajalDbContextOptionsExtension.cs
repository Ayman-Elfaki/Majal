namespace Majal;

#nullable enable

/// <summary>Configuration options for <c>DbContextOptionsBuilder.UseMajal(...)</c>.</summary>
public sealed class MajalEfCoreOptions
{
    private readonly global::System.Collections.Generic.List<IMajalSaveRule> _customSaveRules = [];

    /// <summary>Gets or sets the clock used for audit and soft-delete timestamps.</summary>
    public global::System.TimeProvider? TimeProvider { get; set; }

    /// <summary>Gets or sets whether Majal's save, domain-event, cache-invalidation and after-commit interceptors are registered.</summary>
    public bool EnableInterceptors { get; set; } = true;

    /// <summary>Gets or sets an optional callback to customize <see cref="MajalConventionOptions"/>.</summary>
    public global::System.Action<MajalConventionOptions>? ConfigureConventions { get; set; }

    /// <summary>Gets whether <see cref="UseBare"/> was called so built-in features and conventions are opt-in.</summary>
    public bool Bare { get; private set; }

    /// <summary>Gets whether scope write validation and scope query filters are enabled.</summary>
    public bool ScopesEnabled { get; private set; } = true;

    /// <summary>Gets whether aggregate invariant checks on save are enabled.</summary>
    public bool InvariantsEnabled { get; private set; } = true;

    /// <summary>Gets whether soft-delete interception, query filters, and filtered unique indexes are enabled.</summary>
    public bool SoftDeleteEnabled { get; private set; } = true;

    /// <summary>Gets whether <see cref="IAuditable"/> timestamp stamping is enabled.</summary>
    public bool AuditingEnabled { get; private set; } = true;

    /// <summary>Gets whether aggregate optimistic concurrency version bumping and token mapping are enabled.</summary>
    public bool VersioningEnabled { get; private set; } = true;

    /// <summary>Gets whether <see cref="MajalDomainEventInterceptor"/> is registered.</summary>
    public bool DomainEventsEnabled { get; private set; } = true;

    /// <summary>Gets whether <see cref="MajalCacheInvalidationInterceptor"/> is registered.</summary>
    public bool CacheInvalidationEnabled { get; private set; } = true;

    /// <summary>Gets whether <see cref="MajalAfterCommitInterceptor"/> is registered.</summary>
    public bool AfterCommitEnabled { get; private set; } = true;

    /// <summary>Gets whether translation query filters and localized value conventions are enabled.</summary>
    public bool LocalesEnabled { get; private set; } = true;

    /// <summary>Gets the user-registered custom <see cref="IMajalSaveRule"/> instances.</summary>
    public global::System.Collections.Generic.IReadOnlyList<IMajalSaveRule> CustomSaveRules => _customSaveRules;

    /// <summary>Sets the clock used for audit and soft-delete timestamps.</summary>
    public MajalEfCoreOptions UseClock(global::System.TimeProvider timeProvider)
    {
        TimeProvider = timeProvider ?? throw new global::System.ArgumentNullException(nameof(timeProvider));
        return this;
    }

    /// <summary>
    /// Starts from a clean slate with all built-in features and conventions disabled so you can opt in selectively
    /// with <see cref="UseScopes"/>, <see cref="UseAuditing"/>, <see cref="UseSoftDelete"/>, and so on.
    /// </summary>
    public MajalEfCoreOptions UseBare()
    {
        Bare = true;
        ScopesEnabled = false;
        InvariantsEnabled = false;
        SoftDeleteEnabled = false;
        AuditingEnabled = false;
        VersioningEnabled = false;
        DomainEventsEnabled = false;
        CacheInvalidationEnabled = false;
        AfterCommitEnabled = false;
        LocalesEnabled = false;
        return this;
    }

    /// <summary>Enables or disables scope write validation and the <see cref="MajalQueryFilters.Scope"/> query filter.</summary>
    public MajalEfCoreOptions UseScopes(bool enabled = true)
    {
        ScopesEnabled = enabled;
        return this;
    }

    /// <summary>Enables or disables <see cref="IAggregate.EnsureInvariants"/> checks on save.</summary>
    public MajalEfCoreOptions UseInvariants(bool enabled = true)
    {
        InvariantsEnabled = enabled;
        return this;
    }

    /// <summary>Enables or disables soft-delete interception, the <see cref="MajalQueryFilters.SoftDelete"/> filter, and filtered unique indexes.</summary>
    public MajalEfCoreOptions UseSoftDelete(bool enabled = true)
    {
        SoftDeleteEnabled = enabled;
        return this;
    }

    /// <summary>Enables or disables <see cref="IAuditable"/> timestamp stamping on save.</summary>
    public MajalEfCoreOptions UseAuditing(bool enabled = true)
    {
        AuditingEnabled = enabled;
        return this;
    }

    /// <summary>Enables or disables <see cref="IAggregate.Version"/> bumping and its concurrency token convention.</summary>
    public MajalEfCoreOptions UseVersioning(bool enabled = true)
    {
        VersioningEnabled = enabled;
        return this;
    }

    /// <summary>Enables or disables <see cref="MajalDomainEventInterceptor"/>.</summary>
    public MajalEfCoreOptions UseDomainEvents(bool enabled = true)
    {
        DomainEventsEnabled = enabled;
        return this;
    }

    /// <summary>Enables or disables <see cref="MajalCacheInvalidationInterceptor"/>.</summary>
    public MajalEfCoreOptions UseCacheInvalidation(bool enabled = true)
    {
        CacheInvalidationEnabled = enabled;
        return this;
    }

    /// <summary>Enables or disables <see cref="MajalAfterCommitInterceptor"/>.</summary>
    public MajalEfCoreOptions UseAfterCommit(bool enabled = true)
    {
        AfterCommitEnabled = enabled;
        return this;
    }

    /// <summary>Enables or disables the <see cref="MajalQueryFilters.Translation"/> filter and <see cref="LocalizedValueConvention"/>.</summary>
    public MajalEfCoreOptions UseLocales(bool enabled = true)
    {
        LocalesEnabled = enabled;
        return this;
    }

    /// <summary>Registers a custom <see cref="IMajalSaveRule"/> to execute in <see cref="MajalSaveChangesInterceptor"/>.</summary>
    public MajalEfCoreOptions AddSaveRule(IMajalSaveRule rule)
    {
        _customSaveRules.Add(rule ?? throw new global::System.ArgumentNullException(nameof(rule)));
        return this;
    }

    /// <summary>Registers a custom <see cref="IMajalSaveRule"/> of type <typeparamref name="TRule"/>.</summary>
    public MajalEfCoreOptions AddSaveRule<TRule>()
        where TRule : IMajalSaveRule, new() =>
        AddSaveRule(new TRule());

    internal void ApplyConventionDefaults(MajalConventionOptions conventions)
    {
        if (Bare)
        {
            conventions.UseOnly(MajalConventions.None);
            if (ScopesEnabled) conventions.Enable(MajalConventions.ScopeFilters);
            if (SoftDeleteEnabled) conventions.Enable(MajalConventions.SoftDeleteFilter | MajalConventions.SoftDeleteUniqueIndexes);
            if (VersioningEnabled) conventions.Enable(MajalConventions.VersionToken);
            if (LocalesEnabled) conventions.Enable(MajalConventions.TranslationFilter | MajalConventions.LocalizedValues);
            return;
        }

        if (!ScopesEnabled) conventions.Disable(MajalConventions.ScopeFilters);
        if (!SoftDeleteEnabled) conventions.Disable(MajalConventions.SoftDeleteFilter | MajalConventions.SoftDeleteUniqueIndexes);
        if (!VersioningEnabled) conventions.Disable(MajalConventions.VersionToken);
        if (!LocalesEnabled) conventions.Disable(MajalConventions.TranslationFilter | MajalConventions.LocalizedValues);
    }

    internal global::System.Collections.Generic.List<IMajalSaveRule> BuildSaveRules()
    {
        var rules = new global::System.Collections.Generic.List<IMajalSaveRule>();
        if (ScopesEnabled) rules.Add(new ScopeWriteRule());
        if (InvariantsEnabled) rules.Add(new AggregateInvariantRule());
        if (SoftDeleteEnabled) rules.Add(new SoftDeleteSaveRule());
        if (AuditingEnabled) rules.Add(new AuditSaveRule());
        if (VersioningEnabled) rules.Add(new AggregateVersionSaveRule());
        if (_customSaveRules.Count > 0) rules.AddRange(_customSaveRules);
        return rules;
    }
}

/// <summary>
/// EF Core <see cref="global::Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptionsExtension"/> enabling
/// composition-first Majal configuration on any <see cref="global::Microsoft.EntityFrameworkCore.DbContext"/>.
/// </summary>
public sealed class MajalDbContextOptionsExtension : global::Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptionsExtension
{
    private global::Microsoft.EntityFrameworkCore.Infrastructure.DbContextOptionsExtensionInfo? _info;

    /// <summary>Creates the extension with the given <paramref name="options"/>.</summary>
    public MajalDbContextOptionsExtension(MajalEfCoreOptions options)
    {
        Options = options ?? throw new global::System.ArgumentNullException(nameof(options));
    }

    /// <summary>Gets the configured Majal EF Core options.</summary>
    public MajalEfCoreOptions Options { get; }

    /// <inheritdoc />
    public global::Microsoft.EntityFrameworkCore.Infrastructure.DbContextOptionsExtensionInfo Info => _info ??= new ExtensionInfo(this);

    /// <inheritdoc />
    public void ApplyServices(global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)
    {
    }

    /// <inheritdoc />
    public void Validate(global::Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptions options)
    {
    }

    private sealed class ExtensionInfo(MajalDbContextOptionsExtension extension)
        : global::Microsoft.EntityFrameworkCore.Infrastructure.DbContextOptionsExtensionInfo(extension)
    {
        public override bool IsDatabaseProvider => false;

        public override string LogFragment => "using Majal ";

        public override int GetServiceProviderHashCode() =>
            global::System.HashCode.Combine(
                extension.Options.Bare,
                extension.Options.ScopesEnabled,
                extension.Options.SoftDeleteEnabled,
                extension.Options.VersioningEnabled,
                extension.Options.LocalesEnabled);

        public override bool ShouldUseSameServiceProvider(global::Microsoft.EntityFrameworkCore.Infrastructure.DbContextOptionsExtensionInfo other) =>
            other is ExtensionInfo otherInfo &&
            extension.Options.Bare == otherInfo.ExtensionOptions.Bare &&
            extension.Options.ScopesEnabled == otherInfo.ExtensionOptions.ScopesEnabled &&
            extension.Options.SoftDeleteEnabled == otherInfo.ExtensionOptions.SoftDeleteEnabled &&
            extension.Options.VersioningEnabled == otherInfo.ExtensionOptions.VersioningEnabled &&
            extension.Options.LocalesEnabled == otherInfo.ExtensionOptions.LocalesEnabled;

        private MajalEfCoreOptions ExtensionOptions => extension.Options;

        public override void PopulateDebugInfo(global::System.Collections.Generic.IDictionary<string, string> debugInfo)
        {
            debugInfo["Majal:Interceptors"] = extension.Options.EnableInterceptors.ToString();
            debugInfo["Majal:Bare"] = extension.Options.Bare.ToString();
            debugInfo["Majal:Scopes"] = extension.Options.ScopesEnabled.ToString();
            debugInfo["Majal:Invariants"] = extension.Options.InvariantsEnabled.ToString();
            debugInfo["Majal:SoftDelete"] = extension.Options.SoftDeleteEnabled.ToString();
            debugInfo["Majal:Auditing"] = extension.Options.AuditingEnabled.ToString();
            debugInfo["Majal:Versioning"] = extension.Options.VersioningEnabled.ToString();
            debugInfo["Majal:DomainEvents"] = extension.Options.DomainEventsEnabled.ToString();
            debugInfo["Majal:CacheInvalidation"] = extension.Options.CacheInvalidationEnabled.ToString();
            debugInfo["Majal:AfterCommit"] = extension.Options.AfterCommitEnabled.ToString();
            debugInfo["Majal:Locales"] = extension.Options.LocalesEnabled.ToString();
            debugInfo["Majal:CustomSaveRules"] = extension.Options.CustomSaveRules.Count.ToString();
        }
    }
}

/// <summary>Composition-first <c>UseMajal</c> extensions for <see cref="global::Microsoft.EntityFrameworkCore.DbContextOptionsBuilder"/>.</summary>
public static class MajalDbContextOptionsBuilderExtensions
{
    /// <summary>
    /// Configures Majal on any <see cref="global::Microsoft.EntityFrameworkCore.DbContext"/> without requiring
    /// inheritance from <see cref="MajalDbContext{TLocale}"/>. Pair with <c>configurationBuilder.UseMajal(this)</c>
    /// inside <c>ConfigureConventions</c>.
    /// </summary>
    public static global::Microsoft.EntityFrameworkCore.DbContextOptionsBuilder UseMajal(
        this global::Microsoft.EntityFrameworkCore.DbContextOptionsBuilder optionsBuilder,
        global::System.Action<MajalEfCoreOptions>? configure = null)
    {
        if (optionsBuilder is null) throw new global::System.ArgumentNullException(nameof(optionsBuilder));

        var existing = optionsBuilder.Options.FindExtension<MajalDbContextOptionsExtension>();
        var options = existing?.Options ?? new MajalEfCoreOptions();
        configure?.Invoke(options);

        ((global::Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptionsBuilderInfrastructure)optionsBuilder)
            .AddOrUpdateExtension(new MajalDbContextOptionsExtension(options));

        if (!options.EnableInterceptors)
            return optionsBuilder;

        var core = optionsBuilder.Options.FindExtension<global::Microsoft.EntityFrameworkCore.Infrastructure.CoreOptionsExtension>();
        var existingInterceptors = core?.Interceptors;

        var toAdd = new global::System.Collections.Generic.List<global::Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor>(4);
        if (options.DomainEventsEnabled && !Contains<MajalDomainEventInterceptor>(existingInterceptors))
            toAdd.Add(new MajalDomainEventInterceptor());

        var rules = options.BuildSaveRules();
        if (rules.Count > 0 && !Contains<MajalSaveChangesInterceptor>(existingInterceptors))
            toAdd.Add(new MajalSaveChangesInterceptor(options.TimeProvider, rules));

        if (options.CacheInvalidationEnabled && !Contains<MajalCacheInvalidationInterceptor>(existingInterceptors))
            toAdd.Add(new MajalCacheInvalidationInterceptor());

        if (options.AfterCommitEnabled && !Contains<MajalAfterCommitInterceptor>(existingInterceptors))
            toAdd.Add(new MajalAfterCommitInterceptor());

        if (toAdd.Count > 0)
            optionsBuilder.AddInterceptors(toAdd);

        return optionsBuilder;
    }

    /// <summary>
    /// Typed overload of <see cref="UseMajal(global::Microsoft.EntityFrameworkCore.DbContextOptionsBuilder, global::System.Action{MajalEfCoreOptions}?)"/>.
    /// </summary>
    public static global::Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<TContext> UseMajal<TContext>(
        this global::Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<TContext> optionsBuilder,
        global::System.Action<MajalEfCoreOptions>? configure = null)
        where TContext : global::Microsoft.EntityFrameworkCore.DbContext
    {
        UseMajal((global::Microsoft.EntityFrameworkCore.DbContextOptionsBuilder)optionsBuilder, configure);
        return optionsBuilder;
    }

    private static bool Contains<TInterceptor>(global::System.Collections.Generic.IEnumerable<global::Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor>? interceptors) =>
        interceptors is not null && global::System.Linq.Enumerable.Any(interceptors, static i => i is TInterceptor);
}
