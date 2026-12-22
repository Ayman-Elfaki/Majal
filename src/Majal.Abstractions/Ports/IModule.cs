using System.ComponentModel;

namespace Majal;

/// <summary>A module, implemented by the generator for <c>[Module]</c> classes.</summary>
public interface IModule
{
    static abstract string Name { get; }

    static abstract void Describe(IModuleVisitor visitor);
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

    void Subscriber<TSlice, TEvent>()
        where TSlice : class, new()
        where TEvent : IDomainEvent
    {
    }
}
