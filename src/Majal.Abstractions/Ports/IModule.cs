using System.ComponentModel;

namespace Majal;

/// <summary>A module, implemented by the generator for <c>[Module]</c> classes.</summary>
public interface IModule
{
    static abstract string Name { get; }

    static abstract void Describe(IModuleVisitor visitor);
}

/// <summary>
/// What the generator of another package found in a module. Generators do not see each other's output, so it is not in the
/// module's own description but added to it with a <see cref="ContributesAttribute{TContribution}"/>.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IContribution
{
    static abstract void Describe(IModuleVisitor visitor);
}

/// <summary>Adds to a module, on a partial declaration of it that another generator writes.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class ContributesAttribute<TContribution> : ContributesAttribute
    where TContribution : IContribution
{
    public override void Describe(IModuleVisitor visitor) => TContribution.Describe(visitor);
}

[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class ContributesAttribute : Attribute
{
    public abstract void Describe(IModuleVisitor visitor);
}

/// <summary>
/// Walks what a module contains. Hosting, persistence and web each visit the modules and take what concerns them, so
/// nothing scans assemblies. The members do nothing by default, so new kinds can be added.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IModuleVisitor
{
    /// <summary>What follows belongs to <typeparamref name="TModule"/>.</summary>
    void Module<TModule>()
        where TModule : IModule
    {
    }

    void DependsOn<TModule>()
        where TModule : IModule
    {
    }

    void Aggregate<TAggregate, TId, TRow>()
        where TAggregate : class, IAggregate<TAggregate, TId, TRow>
        where TId : notnull
        where TRow : class, IRow
    {
    }

    void Endpoint<TSlice>()
        where TSlice : class, new()
    {
    }

    void Job<TSlice, TJob>()
        where TSlice : class, new()
        where TJob : class, IJob
    {
    }

    void Reaction<TSlice, TEvent>()
        where TSlice : class, new()
        where TEvent : IDomainEvent
    {
    }

    /// <summary>An interface that extends the repository of an aggregate.</summary>
    void Repository<TRepository, TImplementation>()
        where TRepository : class
        where TImplementation : class, TRepository
    {
    }

    /// <summary>A service, under its own type or under the port it implements.</summary>
    void Service<TService, TImplementation>(bool isSingleton)
        where TService : class
        where TImplementation : class, TService
    {
    }

    void Subscriber<TSlice, TEvent>()
        where TSlice : class, new()
        where TEvent : IDomainEvent
    {
    }
}
