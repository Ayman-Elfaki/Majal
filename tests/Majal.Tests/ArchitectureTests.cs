using System.Reflection;
using Microsoft.CodeAnalysis;

namespace Majal.Tests;

/// <summary>
/// The few rules the public surface keeps as tests: one namespace for everything users write against, sealed attributes,
/// sealed generators, and no settable persistence state on the interfaces the persistence layer maintains.
/// </summary>
public sealed class ArchitectureTests
{
    private static readonly Assembly _types = typeof(EntityAttribute).Assembly;

    private static readonly Assembly[] _publicAssemblies =
    [
        typeof(EntityAttribute).Assembly,
        typeof(IMajalBuilder).Assembly,
    ];

    private static readonly Assembly[] _generators =
    [
        typeof(Generators.Domain.DomainEntityGenerator).Assembly,
        typeof(Generators.Modularity.MajalModularityRegistrationGenerator).Assembly,
        typeof(Generators.Registration.MajalAssemblyRegistrationGenerator).Assembly,
    ];

    [Fact]
    public void KnownAttributes_NameRealTypes()
    {
        var missing = Common.Abstractions.KnownAttributes.All.Where(name => _types.GetType(name) is null);

        Assert.Empty(missing);
    }

    [Fact]
    public void PublicTypes_LiveInTheMajalNamespace()
    {
        var outside = _publicAssemblies.SelectMany(a => a.GetExportedTypes())
            .Where(t => t.Namespace != "Majal")
            .Select(t => t.FullName);

        Assert.Empty(outside);
    }

    [Fact]
    public void Attributes_AreSealed()
    {
        var unsealed = _publicAssemblies.SelectMany(a => a.GetExportedTypes())
            .Where(t => typeof(Attribute).IsAssignableFrom(t) && !t.IsSealed)
            .Select(t => t.FullName);

        Assert.Empty(unsealed);
    }

    [Fact]
    public void Generators_AreSealed()
    {
        var unsealed = _generators.SelectMany(a => a.GetTypes())
            .Where(t => t.GetCustomAttribute<GeneratorAttribute>() is not null && !t.IsSealed)
            .Select(t => t.FullName);

        Assert.Empty(unsealed);
    }

    [Theory]
    [InlineData(typeof(IAuditable))]
    [InlineData(typeof(ISoftDeletable))]
    [InlineData(typeof(ISortable))]
    [InlineData(typeof(IAggregate))]
    [InlineData(typeof(ITimelined))]
    public void PersistenceState_IsNotSettableThroughItsInterface(Type contract)
    {
        var settable = contract.GetProperties().Where(p => p.CanWrite).Select(p => p.Name);

        Assert.Empty(settable);
    }

    [Fact]
    public void Modularity_HasNoEntityFrameworkCoreDependency()
    {
        var efRefs = typeof(IMajalBuilder).Assembly.GetReferencedAssemblies()
            .Where(a => a.Name is not null && a.Name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal))
            .Select(a => a.Name);

        Assert.Empty(efRefs);
    }
}
