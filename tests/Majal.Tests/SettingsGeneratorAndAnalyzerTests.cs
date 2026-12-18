using System.Collections.Immutable;
using Majal.Common.Analyzers;
using Majal.Generators.Registration;
using Majal.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Tests;

public sealed class SettingsGeneratorAndAnalyzerTests
{
    private const string Stubs = """
        namespace Microsoft.Extensions.DependencyInjection
        {
            public interface IServiceCollection : System.Collections.Generic.IList<ServiceDescriptor> { }

            public sealed class ServiceDescriptor
            {
                public System.Type ServiceType { get; } = typeof(object);
                public static ServiceDescriptor Scoped<TService, TImpl>() where TImpl : class, TService => new();
                public static ServiceDescriptor Scoped<TService>(System.Func<System.IServiceProvider, TService> factory) where TService : class => new();
                public static ServiceDescriptor Singleton<TService, TImpl>() where TImpl : class, TService => new();
            }

            public static class ServiceProviderServiceExtensions
            {
                public static T GetRequiredService<T>(this System.IServiceProvider provider) where T : notnull => throw new System.NotImplementedException();
            }
        }

        namespace Microsoft.Extensions.DependencyInjection.Extensions
        {
            public static class ServiceCollectionDescriptorExtensions
            {
                public static void TryAdd(this Microsoft.Extensions.DependencyInjection.IServiceCollection services, Microsoft.Extensions.DependencyInjection.ServiceDescriptor descriptor) { }
            }
        }

        namespace Microsoft.EntityFrameworkCore
        {
            public class DbContext { }
            public sealed class ModelConfigurationBuilder { }
        }

        namespace Majal
        {
            public interface IMajalBuilder
            {
                Microsoft.Extensions.DependencyInjection.IServiceCollection Services { get; }
            }

            public interface IMajalModelContributor
            {
                void ConfigureConventions(Microsoft.EntityFrameworkCore.ModelConfigurationBuilder configurationBuilder, System.IServiceProvider? services);
            }

            public static class MajalModelContributorBuilderExtensions
            {
                public static IMajalBuilder AddModelContributor<T>(IMajalBuilder builder) where T : class, IMajalModelContributor, new() => builder;
            }

            public static class ValueObjectExtensions
            {
                public static void RegisterValueObjectsConventions(Microsoft.EntityFrameworkCore.ModelConfigurationBuilder configurationBuilder) { }
            }

            public interface IMajalSettingsContext { }
            public sealed class MajalSettingsContext(Microsoft.EntityFrameworkCore.DbContext db) : IMajalSettingsContext { }
            public sealed class MajalSettings<T> : ISettings<T> where T : class
            {
                public System.Threading.Tasks.Task<T> GetAsync(System.Threading.CancellationToken ct = default, string? scopeKey = null, System.Func<T>? fallback = null) => throw new System.NotImplementedException();
                public System.Threading.Tasks.Task<VersionedSetting<T>> GetForEditAsync(System.Threading.CancellationToken ct = default, string? scopeKey = null, System.Func<T>? fallback = null) => throw new System.NotImplementedException();
                public System.Threading.Tasks.Task<T> SaveAsync(T values, System.Threading.CancellationToken ct = default, uint? expectedVersion = null, string? scopeKey = null) => throw new System.NotImplementedException();
                public System.Threading.Tasks.Task<bool> DeleteOverrideAsync(string scopeKey, System.Threading.CancellationToken ct = default, uint? expectedVersion = null) => throw new System.NotImplementedException();
            }
        }
        """;

    [Fact]
    public void Generator_EmitsSettingsDefinitionsAndAutoBindsSingleDbContext()
    {
        const string source = """
            using Majal;
            using Microsoft.EntityFrameworkCore;

            namespace App.Data
            {
                public sealed class AppDbContext : DbContext { }
            }

            namespace App.Billing
            {
                [Module]
                public static class BillingModule { }

                [Settings(Scoped = true)]
                public sealed record PaymentSettings(bool OnlineEnabled = true, int MaxRetries = 3)
                {
                    public void Validate() { }
                }

                [Settings("receipts", Module = "custom")]
                public sealed record ReceiptSettings(string Footer)
                {
                    public static ReceiptSettings Default => new("Thanks");
                    public ReceiptSettings Validated() => this;
                }
            }
            """;

        var compilation = GeneratorHarness.Compile(Stubs, source);
        var driver = GeneratorHarness.CreateDriver(new MajalAssemblyRegistrationGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var generatorDiagnostics, TestContext.Current.CancellationToken);

        Assert.Empty(generatorDiagnostics);
        Assert.Empty(output.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error));

        var generated = driver.GetRunResult().GeneratedTrees
            .Single(t => t.FilePath.EndsWith("MajalAssemblyRegistration.g.cs", StringComparison.Ordinal))
            .ToString();

        Assert.Contains("GetRequiredService<global::App.Data.AppDbContext>(sp)", generated);
        Assert.Contains("public string Module => \"billing\";", generated);
        Assert.Contains("public string SectionKey => \"payment\";", generated);
        Assert.Contains("public bool SupportsScopeOverride => true;", generated);
        Assert.Contains("new global::App.Billing.PaymentSettings()", generated);
        Assert.Contains("values.Validate(); return values;", generated);
        Assert.Contains("public string Module => \"custom\";", generated);
        Assert.Contains("public string SectionKey => \"receipts\";", generated);
        Assert.Contains("global::App.Billing.ReceiptSettings.Default", generated);
        Assert.Contains("=> values.Validated();", generated);
    }

    [Fact]
    public async Task Analyzer_ReportsInvalidAndDuplicateSettings_MJ030()
    {
        const string source = """
            using Majal;

            namespace App;

            [Settings]
            public abstract class AbstractSettings { }

            [Settings]
            public sealed record MissingDefaultSettings(int RequiredValue);

            [Settings("dup")]
            public sealed record FirstDupSettings(int A = 1);

            [Settings("dup")]
            public sealed record SecondDupSettings(int B = 2);

            [Settings]
            public sealed record ValidSettings(bool Enabled = true);
            """;

        var diagnostics = await GeneratorHarness.Compile(source)
            .WithAnalyzers([new SettingsAnalyzer()])
            .GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);

        var mj030 = diagnostics.Where(d => d.Id == SettingsAnalyzer.DiagnosticId).ToList();
        Assert.Equal(3, mj030.Count);
        Assert.All(mj030, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
        Assert.Contains(mj030, d => d.GetMessage().Contains("AbstractSettings"));
        Assert.Contains(mj030, d => d.GetMessage().Contains("MissingDefaultSettings"));
        Assert.Contains(mj030, d => d.GetMessage().Contains("Duplicate [Settings] key"));
    }
}
