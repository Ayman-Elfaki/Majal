using Majal.Common.Abstractions;

namespace Majal.Generators.Registration;

public sealed class MajalAssemblyRegistrationTemplate(
    string assembly,
    string valueObjectExtensionsClass,
    IReadOnlyList<MajalAssemblyRegistrationGenerator.Registration> registrations,
    bool hasModules = false,
    bool hasServices = false,
    IReadOnlyList<MajalAssemblyRegistrationGenerator.SettingsRegistration>? settingsRegistrations = null,
    string? singleDbContextType = null) : BaseTemplate
{
    public override string TransformText()
    {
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
        if (registrations.Count > 0 || hasServices || hasSettings)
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
            WriteLine($"global::Majal.{assembly}MajalModularityExtensions.Add{assembly}Services(services);");
        }

        if (hasModules)
        {
            WriteLine($"global::Majal.{assembly}MajalModularityExtensions.Add{assembly}Modules(builder);");
        }

        WriteLine("return builder;");
        PopIndent();
        WriteLines("}");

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

        PopIndent();
        WriteLine("}");

        return ToString();
    }
}
