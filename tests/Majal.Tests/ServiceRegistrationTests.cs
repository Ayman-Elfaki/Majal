using System.Collections.Immutable;
using Majal.Common.Analyzers;
using Majal.Generators.Registration;
using Majal.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Tests;

public sealed class ServiceRegistrationTests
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
                public static ServiceDescriptor KeyedScoped<TService, TImpl>(object? key) where TImpl : class, TService => new();
                public static ServiceDescriptor Singleton<TService, TImpl>() where TImpl : class, TService => new();
                public static ServiceDescriptor Singleton<TService>(System.Func<System.IServiceProvider, TService> factory) where TService : class => new();
                public static ServiceDescriptor KeyedSingleton<TService, TImpl>(object? key) where TImpl : class, TService => new();
                public static ServiceDescriptor Transient<TService, TImpl>() where TImpl : class, TService => new();
                public static ServiceDescriptor KeyedTransient<TService, TImpl>(object? key) where TImpl : class, TService => new();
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
                public static void TryAddEnumerable(this Microsoft.Extensions.DependencyInjection.IServiceCollection services, Microsoft.Extensions.DependencyInjection.ServiceDescriptor descriptor) { }
            }
        }

        namespace Microsoft.EntityFrameworkCore
        {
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
        }
        """;

    [Fact]
    public void Generator_EmitsLifetimesForwardingKeyedAndMultiContracts()
    {
        const string source = """
            using Majal;

            namespace App.Services;

            public interface ICache { }
            public interface IClock { }
            public interface IHandler { }
            public enum ProviderKind { Primary = 1, Backup = 2 }

            [Scoped]
            public sealed class OrderService { }

            [Singleton, Singleton<ICache>]
            public sealed class InMemoryCache : ICache { }

            [Scoped, Scoped<IClock>]
            public sealed class RequestClock : IClock { }

            [Transient<IHandler>(Key = "primary")]
            public sealed class PrimaryHandler : IHandler { }

            [Transient<IHandler>(Key = ProviderKind.Backup)]
            public sealed class BackupHandler : IHandler { }

            [Scoped<IHandler>(Key = 42)]
            public sealed class NumericHandler : IHandler { }
            """;

        var compilation = GeneratorHarness.Compile(Stubs, source);
        var driver = GeneratorHarness.CreateDriver(new MajalAssemblyRegistrationGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var generatorDiagnostics, TestContext.Current.CancellationToken);

        Assert.Empty(generatorDiagnostics);
        Assert.Empty(output.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error));

        var generated = driver.GetRunResult().GeneratedTrees
            .Single(t => t.FilePath.EndsWith("MajalAssemblyRegistration.g.cs", StringComparison.Ordinal))
            .ToString();

        Assert.Contains("AddProbeServices(services);", generated);
        Assert.Contains("public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddProbeServices(", generated);
        Assert.Contains("ServicesRegisteredMarker", generated);
        Assert.Contains("ServiceDescriptor.Scoped<global::App.Services.OrderService, global::App.Services.OrderService>()", generated);
        Assert.Contains("ServiceDescriptor.Singleton<global::App.Services.InMemoryCache, global::App.Services.InMemoryCache>()", generated);
        Assert.Contains("ServiceDescriptor.Singleton<global::App.Services.ICache>(static sp =>", generated);
        Assert.Contains("GetRequiredService<global::App.Services.InMemoryCache>(sp)", generated);
        Assert.Contains("ServiceDescriptor.Scoped<global::App.Services.IClock>(static sp =>", generated);
        Assert.Contains("KeyedTransient<global::App.Services.IHandler, global::App.Services.PrimaryHandler>(\"primary\")", generated);
        Assert.Contains("KeyedTransient<global::App.Services.IHandler, global::App.Services.BackupHandler>((global::App.Services.ProviderKind)2)", generated);
        Assert.Contains("KeyedScoped<global::App.Services.IHandler, global::App.Services.NumericHandler>(42)", generated);
    }

    [Fact]
    public void Generator_OmitsServicesMethod_WhenNoServiceAttributesDeclared()
    {
        const string source = """
            namespace App;
            public sealed class PlainService { }
            """;

        var compilation = GeneratorHarness.Compile(Stubs, source);
        var driver = GeneratorHarness.CreateDriver(new MajalAssemblyRegistrationGenerator())
            .RunGenerators(compilation, TestContext.Current.CancellationToken);

        var generated = driver.GetRunResult().GeneratedTrees
            .Single(t => t.FilePath.EndsWith("MajalAssemblyRegistration.g.cs", StringComparison.Ordinal))
            .ToString();

        Assert.DoesNotContain("AddProbeServices", generated);
        Assert.DoesNotContain("ServicesRegisteredMarker", generated);
    }

    [Fact]
    public async Task Analyzer_ReportsInvalidTargets_MJ027()
    {
        const string source = """
            using Majal;

            namespace App;

            [Scoped]
            public abstract class AbstractSvc { }

            [Singleton]
            public static class StaticSvc { }

            [Transient]
            public sealed class GenericSvc<T> { }

            public sealed class Outer
            {
                [Scoped]
                private sealed class HiddenSvc { }
            }
            """;

        var diagnostics = await Analyze(source);
        var mj027 = diagnostics.Where(d => d.Id == ServiceRegistrationAnalyzer.InvalidTargetId).ToList();

        Assert.Equal(4, mj027.Count);
        Assert.All(mj027, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
    }

    [Fact]
    public async Task Analyzer_ReportsUnimplementedContract_MJ028()
    {
        const string source = """
            using Majal;

            namespace App;

            public interface IFoo { }

            [Scoped<IFoo>]
            public sealed class Bar { }
            """;

        var diagnostics = await Analyze(source);
        var mj028 = diagnostics.Where(d => d.Id == ServiceRegistrationAnalyzer.ContractNotImplementedId).ToList();

        Assert.Single(mj028);
        Assert.Equal(DiagnosticSeverity.Error, mj028[0].Severity);
        Assert.Contains("Bar", mj028[0].GetMessage());
        Assert.Contains("IFoo", mj028[0].GetMessage());
    }

    [Fact]
    public async Task Analyzer_ReportsCaptiveDependency_MJ029_AndIgnoresValidLifetimes()
    {
        const string source = """
            using Majal;

            namespace App;

            public interface IScopedPort { }
            public interface ISingletonPort { }

            [Scoped]
            public sealed class ScopedConcrete { }

            [Scoped<IScopedPort>]
            public sealed class ScopedImpl : IScopedPort { }

            [Singleton<ISingletonPort>]
            public sealed class SingletonImpl : ISingletonPort { }

            [Transient]
            public sealed class TransientHelper { }

            [Singleton]
            public sealed class BadSingleton(ScopedConcrete concrete, IScopedPort port, TransientHelper okTransient, ISingletonPort okSingleton) { }

            [Scoped]
            public sealed class GoodScoped(ISingletonPort singleton, ScopedConcrete concrete) { }
            """;

        var diagnostics = await Analyze(source);
        var mj029 = diagnostics.Where(d => d.Id == ServiceRegistrationAnalyzer.CaptiveDependencyId).ToList();

        Assert.Equal(2, mj029.Count);
        Assert.All(mj029, d => Assert.Equal(DiagnosticSeverity.Warning, d.Severity));
        Assert.Contains(mj029, d => d.GetMessage().Contains("ScopedConcrete"));
        Assert.Contains(mj029, d => d.GetMessage().Contains("IScopedPort"));
    }

    private static async Task<ImmutableArray<Diagnostic>> Analyze(string source) =>
        await GeneratorHarness.Compile(source)
            .WithAnalyzers([new ServiceRegistrationAnalyzer()])
            .GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
}
