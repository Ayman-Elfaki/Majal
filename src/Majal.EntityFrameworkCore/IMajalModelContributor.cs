namespace Majal;

#nullable enable

/// <summary>
/// Contributes EF Core model conventions (such as value-object converters or Data Protection) through dependency
/// injection instead of global static registries.
/// </summary>
public interface IMajalModelContributor
{
    /// <summary>Applies conventions to <paramref name="configurationBuilder"/> using <paramref name="services"/>.</summary>
    void ConfigureConventions(
        global::Microsoft.EntityFrameworkCore.ModelConfigurationBuilder configurationBuilder,
        global::System.IServiceProvider? services);
}

/// <summary>Registers <see cref="IMajalModelContributor"/> implementations in dependency injection.</summary>
public static class MajalModelContributorServiceCollectionExtensions
{
    /// <summary>Registers <typeparamref name="TContributor"/> as an <see cref="IMajalModelContributor"/>.</summary>
    public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddMajalModelContributor<TContributor>(
        this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)
        where TContributor : class, IMajalModelContributor
    {
        if (services is null) throw new global::System.ArgumentNullException(nameof(services));

        global::Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddEnumerable(
            services,
            global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Singleton<IMajalModelContributor, TContributor>());
        return services;
    }

    /// <summary>Registers <paramref name="contributor"/> as an <see cref="IMajalModelContributor"/>.</summary>
    public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddMajalModelContributor(
        this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services,
        IMajalModelContributor contributor)
    {
        if (services is null) throw new global::System.ArgumentNullException(nameof(services));
        if (contributor is null) throw new global::System.ArgumentNullException(nameof(contributor));

        global::Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddEnumerable(
            services,
            global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Singleton(typeof(IMajalModelContributor), contributor));
        return services;
    }
}
