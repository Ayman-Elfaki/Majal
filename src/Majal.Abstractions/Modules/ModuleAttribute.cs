using System;

namespace Majal;

/// <summary>
/// Declares a module boundary in the application. Apply to a module class (which may also implement
/// <c>IMajalModule</c> or declare <c>static void ConfigureServices(IServiceCollection)</c> for automatic registration)
/// or to the assembly with <see cref="Namespace"/> set.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Assembly, AllowMultiple = true, Inherited = false)]
public sealed class ModuleAttribute : Attribute
{
    /// <summary>Initializes a new module attribute whose name defaults to the class name without a trailing <c>Module</c> suffix.</summary>
    public ModuleAttribute()
    {
    }

    /// <summary>Initializes a new module attribute with an explicit module name.</summary>
    /// <param name="name">The unique module name within the assembly.</param>
    public ModuleAttribute(string name)
    {
        Name = name;
    }

    /// <summary>Gets the module name, or <see langword="null"/> to infer it from the decorated class name.</summary>
    public string? Name { get; }

    /// <summary>
    /// Gets or sets the root namespace owned by the module. Required on assembly-level declarations; defaults to the
    /// decorated class's namespace.
    /// </summary>
    public string? Namespace { get; set; }

    /// <summary>Gets or sets the database schema for entities in this module's namespace.</summary>
    public string? Schema { get; set; }

    /// <summary>Gets or sets the module types this module is allowed to depend on (for example, <c>typeof(CatalogModule)</c>).</summary>
    public Type[]? DependsOn { get; set; }

    /// <summary>Gets or sets the module names this module is allowed to depend on (for example, <c>"Catalog"</c>).</summary>
    public string[]? DependsOnNames { get; set; }

    /// <summary>
    /// Gets or sets whether this module may depend on any other module and query any <c>DbSet</c> (for example, a
    /// read-only reporting module). Internal namespaces and <see cref="ModuleInternalAttribute"/> types remain blocked.
    /// </summary>
    public bool Unrestricted { get; set; }

    /// <summary>
    /// Gets or sets the namespace segments under this module that other modules may not reference. Defaults to
    /// <c>["Persistence", "Portal", "Public", "Endpoints"]</c> when <see langword="null"/>.
    /// </summary>
    public string[]? InternalNamespaces { get; set; }
}

/// <summary>
/// Marks a public type declared inside a module as module-private so other modules cannot reference it, even when they
/// declare a dependency on the module or are marked <see cref="ModuleAttribute.Unrestricted"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface | AttributeTargets.Enum | AttributeTargets.Delegate, Inherited = false)]
public sealed class ModuleInternalAttribute : Attribute
{
}
