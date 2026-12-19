namespace Majal;

#nullable enable

/// <summary>
/// Optional contract implemented by a module class to register its services with dependency injection.
/// Majal's generated <c>Add&lt;Assembly&gt;Modules(this IMajalBuilder)</c> and <c>Add&lt;Assembly&gt;(this IMajalBuilder)</c>
/// discover and invoke every reachable <see cref="IMajalModule"/> (and any <see cref="ModuleAttribute"/> class
/// declaring a static <c>ConfigureServices(IServiceCollection)</c> method) in dependency order.
/// </summary>
public interface IMajalModule
{
    /// <summary>Registers the module's services in <paramref name="services"/>.</summary>
    /// <param name="services">The dependency injection service collection.</param>
    static abstract void ConfigureServices(global::Microsoft.Extensions.DependencyInjection.IServiceCollection services);
}
