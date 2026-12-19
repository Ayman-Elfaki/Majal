namespace Majal;

#nullable enable

/// <summary>Configures Majal services in dependency injection via <see cref="MajalServiceCollectionExtensions.AddMajal"/>.</summary>
public interface IMajalBuilder
{
    /// <summary>Gets the underlying service collection.</summary>
    global::Microsoft.Extensions.DependencyInjection.IServiceCollection Services { get; }
}

/// <summary>Registers Majal services through a single unified builder.</summary>
public static class MajalServiceCollectionExtensions
{
    /// <summary>
    /// Configures Majal services (generated assembly registrations, modules, context guard, read-only hints, model
    /// contributors, Data Protection, and ASP.NET Core integrations) in one place.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Configures the <see cref="IMajalBuilder"/>.</param>
    /// <returns>The same service collection.</returns>
    public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddMajal(
        this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services,
        global::System.Action<IMajalBuilder>? configure = null)
    {
        if (services is null) throw new global::System.ArgumentNullException(nameof(services));

        configure?.Invoke(new MajalBuilder(services));
        return services;
    }

    private sealed class MajalBuilder(global::Microsoft.Extensions.DependencyInjection.IServiceCollection services) : IMajalBuilder
    {
        public global::Microsoft.Extensions.DependencyInjection.IServiceCollection Services { get; } = services;
    }
}
