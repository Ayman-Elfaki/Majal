using Microsoft.EntityFrameworkCore;

namespace Majal.EntityFrameworkCore.Tests;

/// <summary>
/// The runtime ships one build per EF Core major version. These tests run once per target framework, and this one makes
/// sure each run really loads that framework's EF Core and Majal build, so the conventions are exercised on both.
/// </summary>
public sealed class EfCoreVersionTests
{
    [Fact]
    public void EachTargetFramework_RunsOnItsOwnEfCoreMajor()
    {
        var efCore = typeof(DbContext).Assembly.GetName().Version!;
        var runtime = typeof(InferredIndexConvention).Assembly;
        var builtFor = runtime.GetCustomAttributes(typeof(System.Runtime.Versioning.TargetFrameworkAttribute), false)
            .Cast<System.Runtime.Versioning.TargetFrameworkAttribute>().Single().FrameworkName;

        Assert.Equal(Environment.Version.Major, efCore.Major);
        Assert.EndsWith($"v{Environment.Version.Major}.0", builtFor);
    }
}
