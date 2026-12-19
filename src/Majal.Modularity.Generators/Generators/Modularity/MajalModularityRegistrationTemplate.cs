using Majal.Common.Abstractions;

namespace Majal.Generators.Modularity;

public sealed class MajalModularityRegistrationTemplate(
    string assembly,
    IReadOnlyList<string> modules,
    IReadOnlyList<MajalModularityRegistrationGenerator.ServiceRegistration> serviceRegistrations) : BaseTemplate
{
    public override string TransformText()
    {
        var hasModules = modules.Count > 0;
        var hasServices = serviceRegistrations.Count > 0;

        Clear();
        WriteFileHeader();
        WriteLines($$"""
            namespace Majal;

            /// <summary>Registers Majal's modularity services and module configurations declared in this project.</summary>
            public static class {{assembly}}MajalModularityExtensions
            {
                /// <summary>
                /// Registers this project's <c>[Scoped]</c>, <c>[Singleton]</c>, and <c>[Transient]</c> services and
                /// <c>[Module]</c>/<see cref="global::Majal.IMajalModule"/> configurations, idempotently even when called again.
                /// </summary>
                /// <param name="builder">The Majal builder.</param>
                /// <returns>The same Majal builder.</returns>
                public static global::Majal.IMajalBuilder Add{{assembly}}Modularity(this global::Majal.IMajalBuilder builder)
                {
                    if (builder is null) throw new global::System.ArgumentNullException(nameof(builder));
            """);

        PushIndent();
        PushIndent();
        if (hasServices)
        {
            WriteLine($"Add{assembly}Services(builder.Services);");
        }

        if (hasModules)
        {
            WriteLine($"Add{assembly}Modules(builder);");
        }

        WriteLine("return builder;");
        PopIndent();
        WriteLines("}");

        if (hasServices)
        {
            WriteLines($$"""

                    /// <summary>
                    /// Registers every <c>[Scoped]</c>, <c>[Singleton]</c>, and <c>[Transient]</c> service declared in this
                    /// project, idempotently even when called again.
                    /// </summary>
                    /// <param name="services">The service collection.</param>
                    /// <returns>The same service collection.</returns>
                    public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection Add{{assembly}}Services(
                        this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)
                    {
                        if (services is null) throw new global::System.ArgumentNullException(nameof(services));
                """);
            PushIndent();
            using (Block("if (!global::System.Linq.Enumerable.Any(services, static d => d.ServiceType == typeof(ServicesRegisteredMarker)))"))
            {
                WriteLine("services.Add(global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Singleton<ServicesRegisteredMarker, ServicesRegisteredMarker>());");
                foreach (var svc in serviceRegistrations)
                {
                    WriteServiceRegistration(svc);
                }
            }

            WriteLine("return services;");
            PopIndent();
            WriteLines("}");
        }

        if (hasModules)
        {
            WriteLines($$"""

                    /// <summary>
                    /// Invokes <c>ConfigureServices</c> on every reachable <c>[Module]</c> and
                    /// <see cref="global::Majal.IMajalModule"/> in this project in topological dependency order,
                    /// idempotently even when called again.
                    /// </summary>
                    /// <param name="builder">The Majal builder.</param>
                    /// <returns>The same Majal builder.</returns>
                    public static global::Majal.IMajalBuilder Add{{assembly}}Modules(
                        this global::Majal.IMajalBuilder builder)
                    {
                        if (builder is null) throw new global::System.ArgumentNullException(nameof(builder));
                        var services = builder.Services;
                """);
            PushIndent();
            using (Block("if (!global::System.Linq.Enumerable.Any(services, static d => d.ServiceType == typeof(ModulesRegisteredMarker)))"))
            {
                WriteLine("services.Add(global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Singleton<ModulesRegisteredMarker, ModulesRegisteredMarker>());");
                foreach (var module in modules)
                {
                    WriteLine($"{module}.ConfigureServices(services);");
                }
            }

            WriteLine("return builder;");
            PopIndent();
            WriteLines("}");
        }

        if (hasModules)
        {
            WriteLines("""

                    private sealed class ModulesRegisteredMarker
                    {
                    }
                """);
        }

        if (hasServices)
        {
            WriteLines("""

                    private sealed class ServicesRegisteredMarker
                    {
                    }
                """);
        }

        PopIndent();
        WriteLine("}");

        return ToString();
    }

    private void WriteServiceRegistration(MajalModularityRegistrationGenerator.ServiceRegistration svc)
    {
        const string sd = "global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor";
        const string ext = "global::Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions";
        const string spExt = "global::Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions";

        if (svc.IsSelf)
        {
            var descriptor = svc.KeyLiteral is { } key
                ? $"{sd}.Keyed{svc.Lifetime}<{svc.Implementation}, {svc.Implementation}>({key})"
                : $"{sd}.{svc.Lifetime}<{svc.Implementation}, {svc.Implementation}>()";
            WriteLine($"{ext}.TryAdd(services, {descriptor});");
            return;
        }

        if (svc.ForwardToSelf)
        {
            WriteLine($"services.Add({sd}.{svc.Lifetime}<{svc.Contract}>(static sp => {spExt}.GetRequiredService<{svc.Implementation}>(sp)));");
            return;
        }

        var contractDescriptor = svc.KeyLiteral is { } contractKey
            ? $"{sd}.Keyed{svc.Lifetime}<{svc.Contract}, {svc.Implementation}>({contractKey})"
            : $"{sd}.{svc.Lifetime}<{svc.Contract}, {svc.Implementation}>()";
        WriteLine($"{ext}.TryAddEnumerable(services, {contractDescriptor});");
    }
}
