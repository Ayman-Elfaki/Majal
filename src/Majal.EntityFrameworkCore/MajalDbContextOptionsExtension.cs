namespace Majal;

#nullable enable

/// <summary>Configuration options for <c>DbContextOptionsBuilder.UseMajal(...)</c>.</summary>
public sealed class MajalEfCoreOptions
{
    /// <summary>Gets or sets the clock used for audit and soft-delete timestamps.</summary>
    public global::System.TimeProvider? TimeProvider { get; set; }

    /// <summary>Gets or sets whether Majal's save, domain-event, cache-invalidation and after-commit interceptors are registered.</summary>
    public bool EnableInterceptors { get; set; } = true;

    /// <summary>Gets or sets an optional callback to customize <see cref="MajalConventionOptions"/>.</summary>
    public global::System.Action<MajalConventionOptions>? ConfigureConventions { get; set; }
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

        public override int GetServiceProviderHashCode() => 0;

        public override bool ShouldUseSameServiceProvider(global::Microsoft.EntityFrameworkCore.Infrastructure.DbContextOptionsExtensionInfo other) =>
            other is ExtensionInfo;

        public override void PopulateDebugInfo(global::System.Collections.Generic.IDictionary<string, string> debugInfo) =>
            debugInfo["Majal:Interceptors"] = extension.Options.EnableInterceptors.ToString();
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

        if (options.EnableInterceptors)
            optionsBuilder.AddMajalInterceptors(options.TimeProvider);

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
}
