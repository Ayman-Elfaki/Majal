using Microsoft.Extensions.DependencyInjection;

namespace Majal.EntityFrameworkCore.Tests.ServiceFixtures;

public interface ITestSharedPort { }
public interface ITestMultiPort { }
public interface ITestKeyedPort { }

[Singleton, Singleton<ITestSharedPort>]
public sealed class TestSharedSingleton : ITestSharedPort { }

[Scoped, Scoped<ITestMultiPort>]
public sealed class TestMultiOne : ITestMultiPort { }

[Scoped<ITestMultiPort>]
public sealed class TestMultiTwo : ITestMultiPort { }

[Transient]
public sealed class TestTransientService { }

[Singleton<ITestKeyedPort>(Key = "alpha")]
public sealed class TestKeyedAlpha : ITestKeyedPort { }

[Singleton<ITestKeyedPort>(Key = "beta")]
public sealed class TestKeyedBeta : ITestKeyedPort { }

public sealed class ServiceRegistrationRuntimeTests
{
    [Fact]
    public void AddServices_ResolvesLifetimesForwardingMultiAndKeyed_Idempotently()
    {
        var services = new ServiceCollection();
        services.AddMajal(majal => majal
            .AddMajalEntityFrameworkCoreTests()
            .AddMajalEntityFrameworkCoreTests());
        services.AddMajalEntityFrameworkCoreTestsServices();

        using var provider = services.BuildServiceProvider();

        // Singleton + forwarded interface share the exact same instance.
        var concrete1 = provider.GetRequiredService<TestSharedSingleton>();
        var port1 = provider.GetRequiredService<ITestSharedPort>();
        Assert.Same(concrete1, port1);

        // Transient returns a new instance each time.
        var t1 = provider.GetRequiredService<TestTransientService>();
        var t2 = provider.GetRequiredService<TestTransientService>();
        Assert.NotSame(t1, t2);

        // Scoped returns same instance within a scope (including forwarded contract) and different across scopes.
        using (var scopeA = provider.CreateScope())
        {
            var multi = scopeA.ServiceProvider.GetServices<ITestMultiPort>().ToList();
            Assert.Equal(2, multi.Count);
            var one = scopeA.ServiceProvider.GetRequiredService<TestMultiOne>();
            Assert.Contains(multi, m => ReferenceEquals(m, one));

            using var scopeB = provider.CreateScope();
            var oneB = scopeB.ServiceProvider.GetRequiredService<TestMultiOne>();
            Assert.NotSame(one, oneB);
        }

        // Keyed resolution.
        Assert.IsType<TestKeyedAlpha>(provider.GetRequiredKeyedService<ITestKeyedPort>("alpha"));
        Assert.IsType<TestKeyedBeta>(provider.GetRequiredKeyedService<ITestKeyedPort>("beta"));
    }
}
