using System.Collections.Immutable;
using Majal.Common.Analyzers;
using Majal.EntityFrameworkCore.Analyzers;
using Majal.Generators.Modularity;
using Majal.Generators.Modules;
using Majal.Generators.Registration;
using Majal.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Tests;

public sealed class ModuleGeneratorAndAnalyzerTests
{
    private const string Stubs = """
        namespace Microsoft.Extensions.DependencyInjection
        {
            public interface IServiceCollection : System.Collections.Generic.IList<ServiceDescriptor> { }
            public sealed class ServiceDescriptor
            {
                public System.Type ServiceType { get; } = typeof(object);
                public static ServiceDescriptor Singleton<TService, TImpl>() => new();
            }
        }

        namespace Microsoft.EntityFrameworkCore
        {
            public class DbSet<TEntity> where TEntity : class { }
            public class DbContext
            {
                public DbSet<TEntity> Set<TEntity>() where TEntity : class => new();
            }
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

            public interface IMajalModule
            {
                static abstract void ConfigureServices(Microsoft.Extensions.DependencyInjection.IServiceCollection services);
            }
        }
        """;
    [Fact]
    public void SchemaGenerator_EmitsDatabaseSchemaForModuleClasses_AndSkipsExplicit()
    {
        const string source = """
            using Majal;

            [assembly: DatabaseSchema("custom_orders", Namespace = "App.Orders")]

            namespace App.Catalog
            {
                [Module(Schema = "catalog")]
                public static class CatalogModule { }
            }

            namespace App.Orders
            {
                [Module(Schema = "orders")]
                public static class OrdersModule { }
            }

            namespace App.Reporting
            {
                [Module(Unrestricted = true)]
                public static class ReportingModule { }
            }
            """;

        var result = GeneratorHarness.Run(source, new ModuleSchemaGenerator());

        Assert.Empty(result.GeneratorDiagnostics);
        Assert.Empty(result.CompilationErrors);

        var generated = result.Generated("MajalModuleSchemas.g.cs");
        Assert.Contains("[assembly: global::Majal.DatabaseSchema(\"catalog\", Namespace = \"App.Catalog\")]", generated);
        Assert.DoesNotContain("App.Orders", generated);
        Assert.DoesNotContain("App.Reporting", generated);
    }

    [Fact]
    public void SchemaGenerator_EmitsNothing_WhenNoModuleDeclaresSchema()
    {
        const string source = """
            using Majal;

            namespace App.Reporting
            {
                [Module(Unrestricted = true)]
                public static class ReportingModule { }
            }
            """;

        var result = GeneratorHarness.Run(source, new ModuleSchemaGenerator());

        Assert.Empty(result.GeneratorDiagnostics);
        Assert.Empty(result.GeneratedTrees);
    }

    [Fact]
    public void AssemblyRegistration_WiresModulesInTopologicalOrder_Idempotently()
    {
        const string source = """
            using Majal;
            using Microsoft.Extensions.DependencyInjection;

            namespace App.Catalog
            {
                [Module]
                public sealed class CatalogModule : IMajalModule
                {
                    public static void ConfigureServices(IServiceCollection services) { }
                }
            }

            namespace App.Sales
            {
                [Module(DependsOn = [typeof(App.Catalog.CatalogModule)])]
                public static class SalesModule
                {
                    public static void ConfigureServices(IServiceCollection services) { }
                }
            }

            namespace App.Billing
            {
                [Module(DependsOnNames = ["Catalog", "Sales"])]
                public sealed class BillingModule : IMajalModule
                {
                    public static void ConfigureServices(IServiceCollection services) { }
                }
            }
            """;

        var compilation = CompileWithEfCore(source);
        var driver = GeneratorHarness.CreateDriver(new MajalModularityRegistrationGenerator(), new MajalAssemblyRegistrationGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var generatorDiagnostics, TestContext.Current.CancellationToken);

        Assert.Empty(generatorDiagnostics);
        var errors = output.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.Empty(errors);

        var trees = driver.GetRunResult().GeneratedTrees;
        var modularityGenerated = trees
            .Single(t => t.FilePath.EndsWith("ProbeModularityExtensions.g.cs", StringComparison.Ordinal))
            .ToString();
        var efGenerated = trees
            .Single(t => t.FilePath.EndsWith("MajalAssemblyRegistration.g.cs", StringComparison.Ordinal))
            .ToString();

        var catalogIdx = modularityGenerated.IndexOf("global::App.Catalog.CatalogModule.ConfigureServices(services);", StringComparison.Ordinal);
        var salesIdx = modularityGenerated.IndexOf("global::App.Sales.SalesModule.ConfigureServices(services);", StringComparison.Ordinal);
        var billingIdx = modularityGenerated.IndexOf("global::App.Billing.BillingModule.ConfigureServices(services);", StringComparison.Ordinal);

        Assert.True(catalogIdx > 0, modularityGenerated);
        Assert.True(salesIdx > catalogIdx, modularityGenerated);
        Assert.True(billingIdx > salesIdx, modularityGenerated);
        Assert.Contains("ModulesRegisteredMarker", modularityGenerated);
        Assert.Contains("global::Majal.ProbeMajalModularityExtensions.AddProbeModules(builder);", efGenerated);
        Assert.DoesNotContain("ModulesRegisteredMarker", efGenerated);
    }

    [Fact]
    public void AssemblyRegistration_OmitsModuleMarker_WhenNoModulesDeclared()
    {
        const string source = """
            namespace App;
            public sealed class PlainService { }
            """;

        var compilation = CompileWithEfCore(source);
        var driver = GeneratorHarness.CreateDriver(new MajalModularityRegistrationGenerator(), new MajalAssemblyRegistrationGenerator())
            .RunGenerators(compilation, TestContext.Current.CancellationToken);

        var trees = driver.GetRunResult().GeneratedTrees;
        Assert.DoesNotContain(trees, t => t.FilePath.EndsWith("ProbeModularityExtensions.g.cs", StringComparison.Ordinal));

        var generated = trees
            .Single(t => t.FilePath.EndsWith("MajalAssemblyRegistration.g.cs", StringComparison.Ordinal))
            .ToString();

        Assert.DoesNotContain("ModulesRegisteredMarker", generated);
        Assert.DoesNotContain("ConfigureServices", generated);
    }

    [Fact]
    public async Task BoundaryAnalyzer_ReportsForbiddenDependency_AndAllowsDependsOnAndUnrestricted()
    {
        const string source = """
            using Majal;

            namespace App.Catalog
            {
                [Module]
                public static class CatalogModule { }

                public sealed class ProductDto { }
            }

            namespace App.Identity
            {
                [Module]
                public static class IdentityModule { }

                public sealed class UserDto { }
            }

            namespace App.Sales
            {
                using App.Catalog;   // allowed
                using App.Identity;  // MJ022

                [Module(DependsOn = [typeof(App.Catalog.CatalogModule)])]
                public static class SalesModule { }

                public sealed class OrderService
                {
                    public ProductDto? Product { get; set; }
                    public UserDto? User { get; set; }
                    public App.Identity.UserDto? QualifiedUser { get; set; } // deduplicated because using App.Identity was reported
                }
            }

            namespace App.Reporting
            {
                using App.Catalog;
                using App.Identity;

                [Module(Unrestricted = true)]
                public static class ReportingModule { }

                public sealed class ReportService
                {
                    public ProductDto? Product { get; set; }
                    public UserDto? User { get; set; }
                }
            }
            """;

        var diagnostics = await AnalyzeBoundaries(source);

        var mj022 = diagnostics.Where(d => d.Id == ModuleBoundaryAnalyzer.ForbiddenDependencyId).ToList();
        Assert.Single(mj022);
        Assert.Equal(DiagnosticSeverity.Warning, mj022[0].Severity);
        Assert.Contains("Sales", mj022[0].GetMessage());
        Assert.Contains("Identity", mj022[0].GetMessage());
        Assert.DoesNotContain(diagnostics, d => d.Id == ModuleBoundaryAnalyzer.CycleOrUnknownDependencyId);
        Assert.DoesNotContain(diagnostics, d => d.Id == ModuleBoundaryAnalyzer.InvalidDeclarationId);
    }

    [Fact]
    public async Task BoundaryAnalyzer_ReportsInternalNamespaceAndModuleInternalType_EvenForUnrestricted()
    {
        const string source = """
            using Majal;

            namespace App.Catalog
            {
                [Module]
                public static class CatalogModule { }

                [ModuleInternal]
                public sealed class CatalogSecret { }
            }

            namespace App.Catalog.Persistence
            {
                public sealed class ProductConfig { }
            }

            namespace App.Catalog.Portal
            {
                public sealed class PortalEndpoint { }
            }

            namespace App.Reporting
            {
                using App.Catalog;
                using App.Catalog.Persistence; // MJ024
                using App.Catalog.Portal;      // MJ024

                [Module(Unrestricted = true)]
                public static class ReportingModule { }

                public sealed class ReportService
                {
                    public CatalogSecret? Secret { get; set; } // MJ024
                }
            }
            """;

        var diagnostics = await AnalyzeBoundaries(source);

        var mj024 = diagnostics.Where(d => d.Id == ModuleBoundaryAnalyzer.InternalBoundaryId).ToList();
        Assert.Equal(3, mj024.Count);
        Assert.All(mj024, d => Assert.Equal(DiagnosticSeverity.Warning, d.Severity));
        Assert.Contains(mj024, d => d.GetMessage().Contains("App.Catalog.Persistence"));
        Assert.Contains(mj024, d => d.GetMessage().Contains("App.Catalog.Portal"));
        Assert.Contains(mj024, d => d.GetMessage().Contains("CatalogSecret"));
    }

    [Fact]
    public async Task BoundaryAnalyzer_ReportsCyclesAndUnknownDependencies()
    {
        const string source = """
            using Majal;

            namespace App.Alpha
            {
                [Module(DependsOnNames = ["Beta", "Ghost"])]
                public static class AlphaModule { }
            }

            namespace App.Beta
            {
                [Module(DependsOn = [typeof(App.Alpha.AlphaModule)])]
                public static class BetaModule { }
            }
            """;

        var diagnostics = await AnalyzeBoundaries(source);

        var mj023 = diagnostics.Where(d => d.Id == ModuleBoundaryAnalyzer.CycleOrUnknownDependencyId).ToList();
        Assert.Equal(2, mj023.Count);
        Assert.All(mj023, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
        Assert.Contains(mj023, d => d.GetMessage().Contains("Ghost"));
        Assert.Contains(mj023, d => d.GetMessage().Contains("Cyclic"));
    }

    [Fact]
    public async Task BoundaryAnalyzer_ReportsInvalidDeclarations()
    {
        const string source = """
            using Majal;

            [assembly: Module("NoNs")]
            [assembly: Module("Dup", Namespace = "App.One")]
            [assembly: Module("Dup", Namespace = "App.Two")]

            namespace App.Three
            {
                public sealed class NotAModule { }

                [Module(DependsOn = [typeof(NotAModule)])]
                public static class ThreeModule { }
            }
            """;

        var diagnostics = await AnalyzeBoundaries(source);

        var mj026 = diagnostics.Where(d => d.Id == ModuleBoundaryAnalyzer.InvalidDeclarationId).ToList();
        Assert.Equal(3, mj026.Count);
        Assert.All(mj026, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
        Assert.Contains(mj026, d => d.GetMessage().Contains("NoNs"));
        Assert.Contains(mj026, d => d.GetMessage().Contains("Duplicate module name 'Dup'"));
        Assert.Contains(mj026, d => d.GetMessage().Contains("NotAModule"));
    }

    [Fact]
    public async Task BoundaryAnalyzer_SupportsAssemblyLevelModules()
    {
        const string source = """
            using Majal;

            [assembly: Module("Catalog", Namespace = "App.Catalog", Schema = "catalog")]
            [assembly: Module("Sales", Namespace = "App.Sales", DependsOnNames = ["Catalog"])]
            [assembly: Module("Billing", Namespace = "App.Billing")]

            namespace App.Catalog { public sealed class Product { } }
            namespace App.Billing { public sealed class Invoice { } }

            namespace App.Sales
            {
                using App.Catalog; // allowed
                using App.Billing; // MJ022

                public sealed class OrderService
                {
                    public Product? P { get; set; }
                    public Invoice? I { get; set; }
                }
            }
            """;

        var diagnostics = await AnalyzeBoundaries(source);

        var mj022 = diagnostics.Where(d => d.Id == ModuleBoundaryAnalyzer.ForbiddenDependencyId).ToList();
        Assert.Single(mj022);
        Assert.Contains("Sales", mj022[0].GetMessage());
        Assert.Contains("Billing", mj022[0].GetMessage());
    }

    [Fact]
    public async Task DbSetAccessAnalyzer_ReportsForbiddenPropertyAndSetAccess()
    {
        const string source = """
            using Majal;
            using Microsoft.EntityFrameworkCore;

            namespace App.Catalog
            {
                [Module]
                public static class CatalogModule { }
                public sealed class Product { }
            }

            namespace App.Identity
            {
                [Module]
                public static class IdentityModule { }
                public sealed class User { }
            }

            namespace App.Data
            {
                public sealed class AppDbContext : DbContext
                {
                    public DbSet<App.Catalog.Product> Products => Set<App.Catalog.Product>();
                    public DbSet<App.Identity.User> Users => Set<App.Identity.User>();
                }
            }

            namespace App.Sales
            {
                [Module(DependsOn = [typeof(App.Catalog.CatalogModule)])]
                public static class SalesModule { }

                public sealed class SalesReader
                {
                    public object Read(App.Data.AppDbContext db)
                    {
                        var ok = db.Products;
                        var badProp = db.Users;
                        var badSet = db.Set<App.Identity.User>();
                        return (ok, badProp, badSet);
                    }
                }
            }

            namespace App.Reporting
            {
                [Module(Unrestricted = true)]
                public static class ReportingModule { }

                public sealed class ReportingReader
                {
                    public object Read(App.Data.AppDbContext db) => (db.Products, db.Users, db.Set<App.Identity.User>());
                }
            }
            """;

        var compilation = CompileWithEfCore(source);
        var diagnostics = await compilation
            .WithAnalyzers([new ModuleDbSetAccessAnalyzer()])
            .GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);

        var mj025 = diagnostics.Where(d => d.Id == ModuleDbSetAccessAnalyzer.DiagnosticId).ToList();
        Assert.Equal(2, mj025.Count);
        Assert.All(mj025, d =>
        {
            Assert.Equal(DiagnosticSeverity.Warning, d.Severity);
            Assert.Contains("Sales", d.GetMessage());
            Assert.Contains("User", d.GetMessage());
            Assert.Contains("Identity", d.GetMessage());
        });
    }

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeBoundaries(string source) =>
        await GeneratorHarness.Compile(source)
            .WithAnalyzers([new ModuleBoundaryAnalyzer()])
            .GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);

    private static CSharpCompilation CompileWithEfCore(string source) =>
        GeneratorHarness.Compile(Stubs, source);
}
