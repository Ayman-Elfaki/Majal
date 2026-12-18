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

/// <summary>Registers <see cref="IMajalModelContributor"/> implementations on an <see cref="IMajalBuilder"/>.</summary>
public static class MajalModelContributorBuilderExtensions
{
    /// <summary>Registers <typeparamref name="TContributor"/> as an <see cref="IMajalModelContributor"/>.</summary>
    public static IMajalBuilder AddModelContributor<TContributor>(this IMajalBuilder builder)
        where TContributor : class, IMajalModelContributor
    {
        if (builder is null) throw new global::System.ArgumentNullException(nameof(builder));

        global::Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddEnumerable(
            builder.Services,
            global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Singleton<IMajalModelContributor, TContributor>());
        return builder;
    }

    /// <summary>Registers <paramref name="contributor"/> as an <see cref="IMajalModelContributor"/>.</summary>
    public static IMajalBuilder AddModelContributor(this IMajalBuilder builder, IMajalModelContributor contributor)
    {
        if (builder is null) throw new global::System.ArgumentNullException(nameof(builder));
        if (contributor is null) throw new global::System.ArgumentNullException(nameof(contributor));

        global::Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddEnumerable(
            builder.Services,
            global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Singleton(typeof(IMajalModelContributor), contributor));
        return builder;
    }
}
