namespace Majal;

#nullable enable

/// <summary>Base DbContext that applies Majal's conventions and interceptors with a translatable locale.</summary>
public abstract class MajalDbContext<TLocale> : Microsoft.EntityFrameworkCore.DbContext, ITranslatableDbContext<TLocale>, IMajalServicesContext
{
    /// <summary>Initializes a new instance of the <see cref="MajalDbContext{TLocale}"/> class.</summary>
    protected MajalDbContext()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="MajalDbContext{TLocale}"/> class.</summary>
    /// <param name="options">The EF Core options for the context.</param>
    protected MajalDbContext(Microsoft.EntityFrameworkCore.DbContextOptions options)
        : base(options)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="MajalDbContext{TLocale}"/> class.</summary>
    /// <param name="options">The EF Core options for the context.</param>
    /// <param name="locale">The current locale used for translatable entity filtering.</param>
    protected MajalDbContext(Microsoft.EntityFrameworkCore.DbContextOptions options, TLocale locale)
        : base(options)
    {
        Locale = locale;
    }

    /// <summary>Gets or sets the current locale used when applying translatable query filters.</summary>
    public virtual TLocale Locale { get; set; } = default!;

    /// <summary>
    /// Gets or sets the service provider of the current scope, which domain event reactions and the cache invalidator
    /// are resolved from. Leave it unset with <c>AddDbContext</c>; set it for pooled contexts (whose own provider is
    /// the root one) and for contexts created with <see langword="new"/>.
    /// </summary>
    public global::System.IServiceProvider? Services { get; set; }

    /// <summary>
    /// Gets the clock used to stamp audit and deletion times. Override it (for example from an injected
    /// <see cref="global::System.TimeProvider"/>) to control time in tests.
    /// </summary>
    protected virtual global::System.TimeProvider TimeProvider => global::System.TimeProvider.System;

    /// <inheritdoc />
    protected override void ConfigureConventions(Microsoft.EntityFrameworkCore.ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.UseMajal<TLocale, MajalDbContext<TLocale>>(this);
    }

    /// <inheritdoc />
    protected override void OnConfiguring(Microsoft.EntityFrameworkCore.DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        optionsBuilder.AddMajalInterceptors(TimeProvider);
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

    /// <summary>Applies Majal's model conventions, enums stored as names, declared string lengths, value object and timeline conversions, soft-delete-aware unique indexes, and the soft-delete, scope and locale query filters.</summary>
    /// <typeparam name="TLocale">The locale type used by the translatable entities.</typeparam>
    /// <typeparam name="TContext">The DbContext type implementing <see cref="ITranslatableDbContext{TLocale}"/>.</typeparam>
    /// <param name="configurationBuilder">The EF Core model configuration builder.</param>
    /// <param name="dbContext">The current context instance used to resolve the locale.</param>
    /// <returns>The same configuration builder instance.</returns>
    public static Microsoft.EntityFrameworkCore.ModelConfigurationBuilder UseMajal<TLocale, TContext>(this Microsoft.EntityFrameworkCore.ModelConfigurationBuilder configurationBuilder, TContext dbContext)
        where TContext : Microsoft.EntityFrameworkCore.DbContext, ITranslatableDbContext<TLocale>
    {
        if (configurationBuilder is null)
            throw new System.ArgumentNullException(nameof(configurationBuilder));

        if (dbContext is null)
            throw new System.ArgumentNullException(nameof(dbContext));

        configurationBuilder.RegisterValueObjectsConventions();
        configurationBuilder.Properties<global::System.Collections.Generic.IReadOnlyList<TimelineEntry>>()
            .HaveConversion<MajalJsonConverter<global::System.Collections.Generic.IReadOnlyList<TimelineEntry>>, MajalJsonComparer<global::System.Collections.Generic.IReadOnlyList<TimelineEntry>>>();
        configurationBuilder.Conventions.Add(_ => new MajalModelConvention());
        configurationBuilder.Conventions.Add(_ => new EnumStorageConvention());
        configurationBuilder.Conventions.Add(_ => new DeclaredMaxLengthConvention());
        configurationBuilder.Conventions.Add(_ => new SoftDeleteFilterConvention());
        configurationBuilder.Conventions.Add(services => new SoftDeleteUniqueIndexConvention(services));
        foreach (var scopeConvention in MajalScopes.ConventionsFor(dbContext))
            configurationBuilder.Conventions.Add(_ => scopeConvention);
        configurationBuilder.Conventions.Add(_ => new TranslatableFilterConvention<TLocale, TContext>(dbContext));
        return configurationBuilder;
    }
}
