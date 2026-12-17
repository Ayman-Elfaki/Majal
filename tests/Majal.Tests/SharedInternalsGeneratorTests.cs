using Majal.EntityFrameworkCore.Generators;
using Majal.Generators.ValueObjects;
using Majal.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Majal.Tests;

/// <summary>
/// A project that references another Majal project and shares its internals (InternalsVisibleTo) must not emit the
/// generated types a second time: that is CS0436 on the type and CS0121 on the extension method.
/// </summary>
public sealed class SharedInternalsGeneratorTests
{
    private const string Domain =
        """
        using System.Runtime.CompilerServices;
        [assembly: InternalsVisibleTo("Host")]
        namespace Majal { public interface IMajalReadOnlyContext { bool IsReadOnly { get; } } }
        namespace Microsoft.AspNetCore.DataProtection { public interface IDataProtectionProvider; public static class DataProtectionCommonExtensions; }
        namespace Microsoft.EntityFrameworkCore { public class ModelConfigurationBuilder; }
        """;

    [Fact]
    public void ADependentProject_DoesNotEmitThePacksOrTheValueObjectExtensionsTwice()
    {
        var generators = new IIncrementalGenerator[] { new StaticArtifactsGenerator(), new ValueObjectEfCoreGenerator() };
        var domain = GeneratorHarness.Compile(Domain).WithAssemblyName("Domain");
        GeneratorHarness.CreateDriver(generators)
            .RunGeneratorsAndUpdateCompilation(domain, out var domainOutput, out _, TestContext.Current.CancellationToken);

        var host = GeneratorHarness.Compile(Domain.Replace("[assembly: InternalsVisibleTo(\"Host\")]", ""))
            .WithAssemblyName("Host")
            .AddReferences(domainOutput.ToMetadataReference());
        var driver = GeneratorHarness.CreateDriver(generators)
            .RunGeneratorsAndUpdateCompilation(host, out _, out _, TestContext.Current.CancellationToken);

        var generated = driver.GetRunResult().GeneratedTrees.Select(t => t.ToString()).ToList();
        Assert.DoesNotContain(generated, t => t.Contains("class MajalDataProtection"));
        Assert.Contains(generated, t => t.Contains("class ValueObjectExtensions_Host"));
        Assert.DoesNotContain(generated, t => t.Contains("internal static class ValueObjectExtensions\n") || t.Contains("this global::Microsoft"));
    }
}
