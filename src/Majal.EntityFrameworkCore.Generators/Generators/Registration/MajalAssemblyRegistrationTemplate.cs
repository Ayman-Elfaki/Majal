using Majal.Common.Abstractions;

namespace Majal.Generators.Registration;

public sealed class MajalAssemblyRegistrationTemplate(
    string assembly,
    string valueObjectExtensionsClass,
    IReadOnlyList<MajalAssemblyRegistrationGenerator.Registration> registrations) : BaseTemplate
{
    public override string TransformText()
    {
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
        if (registrations.Count > 0)
        {
            WriteLine("var services = builder.Services;");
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

        WriteLine("return builder;");
        PopIndent();
        WriteLines($$"""
                }

                private sealed class ValueObjectModelContributor : global::Majal.IMajalModelContributor
                {
                    public void ConfigureConventions(
                        global::Microsoft.EntityFrameworkCore.ModelConfigurationBuilder configurationBuilder,
                        global::System.IServiceProvider? services) =>
                        {{valueObjectExtensionsClass}}.RegisterValueObjectsConventions(configurationBuilder);
                }
            """);
        PopIndent();
        WriteLine("}");

        return ToString();
    }
}
