using Majal.Common.Abstractions;

namespace Majal.Generators.Registration;

public sealed class MajalAssemblyRegistrationTemplate(
    string assembly,
    string valueObjectExtensionsClass,
    IReadOnlyList<MajalAssemblyRegistrationGenerator.Registration> registrations,
    IReadOnlyList<string>? modules = null,
    IReadOnlyList<MajalAssemblyRegistrationGenerator.ServiceRegistration>? serviceRegistrations = null,
    IReadOnlyList<MajalAssemblyRegistrationGenerator.SettingsRegistration>? settingsRegistrations = null,
    string? singleDbContextType = null) : BaseTemplate
{
    public override string TransformText()
    {
        var hasModules = modules is { Count: > 0 };
        var hasServices = serviceRegistrations is { Count: > 0 };
        var hasSettings = settingsRegistrations is { Count: > 0 };
        Clear();
        WriteFileHeader();
        WriteLines($$"""
            namespace Majal;

            /// <summary>Registers Majal's value-object conventions and domain event reactions declared in this project.</summary>
            public static class {{assembly}}MajalBuilderExtensions
            {
                /// <summary>
                /// Registers this project's value-object EF Core conventions (<see cref="global::Majal.IMajalModelContributor"/>)
                /// and every <see cref="IDomainEventReaction{TEvent}"/> and <see cref="IDomainEventReaction{TEvent, TContext}"/>
                /// declared in this project, idempotently even when called again.
                /// </summary>
                /// <param name="builder">The Majal builder.</param>
                /// <returns>The same Majal builder.</returns>
                public static global::Majal.IMajalBuilder Add{{assembly}}(this global::Majal.IMajalBuilder builder)
                {
                    if (builder is null) throw new global::System.ArgumentNullException(nameof(builder));
            """);

        PushIndent();
        PushIndent();
        WriteLine("global::Majal.MajalModelContributorBuilderExtensions.AddModelContributor<ValueObjectModelContributor>(builder);");
        if (registrations.Count > 0 || hasModules || hasServices || hasSettings)
        {
            WriteLine("var services = builder.Services;");
        }

        if (registrations.Count > 0)
        {
            foreach (var registration in registrations)
            {
                WriteLine("global::Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddEnumerable(services,");
                WriteLine($"    global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Scoped<{registration.Contract}, {registration.Reaction}>());");
            }

            foreach (var dispatcher in registrations
                         .Select(r => r.DispatcherType)
                         .Distinct(StringComparer.Ordinal)
                         .OrderBy(d => d.Contains(','))
                         .ThenBy(d => d, StringComparer.Ordinal))
            {
                WriteLine("global::Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddEnumerable(services,");
                WriteLine($"    global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Singleton<global::Majal.IMajalEventDispatcher, {dispatcher}>());");
            }
        }

        if (hasSettings)
        {
            if (singleDbContextType is not null)
            {
                WriteLine($"global::Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAdd(services, global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Scoped<global::Majal.IMajalSettingsContext>(static sp => new global::Majal.MajalSettingsContext(global::Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<{singleDbContextType}>(sp))));");
            }

            for (var i = 0; i < settingsRegistrations!.Count; i++)
            {
                var setting = settingsRegistrations[i];
                WriteLine($"global::Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAdd(services, global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Singleton<global::Majal.ISettingsDefinition<{setting.TypeName}>, SettingsDef_{i}>());");
                WriteLine($"global::Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAdd(services, global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Scoped<global::Majal.ISettings<{setting.TypeName}>, global::Majal.MajalSettings<{setting.TypeName}>>());");
            }
        }

        if (hasServices)
        {
            WriteLine($"Add{assembly}Services(services);");
        }

        if (hasModules)
        {
            using (Block("if (!global::System.Linq.Enumerable.Any(services, static d => d.ServiceType == typeof(ModulesRegisteredMarker)))"))
            {
                WriteLine("services.Add(global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Singleton<ModulesRegisteredMarker, ModulesRegisteredMarker>());");
                foreach (var module in modules!)
                {
                    WriteLine($"{module}.ConfigureServices(services);");
                }
            }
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
                foreach (var svc in serviceRegistrations!)
                {
                    WriteServiceRegistration(svc);
                }
            }

            WriteLine("return services;");
            PopIndent();
            WriteLines("}");
        }

        WriteLines($$"""

                private sealed class ValueObjectModelContributor : global::Majal.IMajalModelContributor
                {
                    public void ConfigureConventions(
                        global::Microsoft.EntityFrameworkCore.ModelConfigurationBuilder configurationBuilder,
                        global::System.IServiceProvider? services) =>
                        {{valueObjectExtensionsClass}}.RegisterValueObjectsConventions(configurationBuilder);
                }
            """);

        if (hasSettings)
        {
            for (var i = 0; i < settingsRegistrations!.Count; i++)
            {
                var s = settingsRegistrations[i];
                var moduleLiteral = Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(s.Module, quote: true);
                var keyLiteral = Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(s.SectionKey, quote: true);
                var scopedLiteral = s.Scoped ? "true" : "false";
                var validateBody = s.ValidateIsBlock
                    ? $"{{ {s.ValidateExpression} }}"
                    : $"=> {s.ValidateExpression};";

                WriteLines($$"""

                        private sealed class SettingsDef_{{i}} : global::Majal.ISettingsDefinition<{{s.TypeName}}>
                        {
                            public string Module => {{moduleLiteral}};
                            public string SectionKey => {{keyLiteral}};
                            public bool SupportsScopeOverride => {{scopedLiteral}};
                            public {{s.TypeName}} CreateDefault() => {{s.DefaultExpression}};
                            public {{s.TypeName}} Validate({{s.TypeName}} values) {{validateBody}}
                        }
                    """);
            }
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

    private void WriteServiceRegistration(MajalAssemblyRegistrationGenerator.ServiceRegistration svc)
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
