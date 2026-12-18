using System;

namespace Majal;

/// <summary>
/// Names the tables of the entities in this assembly from their type names, so they need no <c>ToTable(...)</c>:
/// <c>[assembly: TableNaming]</c> maps <c>PricingChange</c> to <c>pricing_changes</c>. Explicit configuration
/// (<c>ToTable</c>, <c>[Table]</c>) wins, and derived types in a hierarchy keep their root's table.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class TableNamingAttribute : Attribute
{
    /// <summary>Gets or sets whether names are snake_case (<c>pricing_change</c>). Defaults to <see langword="true"/>.</summary>
    public bool SnakeCase { get; set; } = true;

    /// <summary>
    /// Gets or sets whether the last word is made plural using Humanizer English pluralization (<c>category</c> to
    /// <c>categories</c>, <c>box</c> to <c>boxes</c>, <c>person</c> to <c>people</c>). Defaults to <see langword="true"/>.
    /// Domain-specific overrides can use <c>[Table]</c>, <c>ToTable</c>, or the EF Core package's
    /// <c>TableNamingOptions.Pluralize</c>.
    /// </summary>
    public bool Plural { get; set; } = true;
}

/// <summary>
/// Puts tables in a database schema: on an entity, its own table; on the assembly with <see cref="Namespace"/>, every
/// entity in that namespace or below it, such as one schema per module:
/// <c>[assembly: DatabaseSchema("schedules", Namespace = "Hotel.Schedules")]</c>. The most specific one wins (entity,
/// then the longest namespace), and explicit configuration (<c>ToTable(name, schema)</c>, <c>HasDefaultSchema</c> is
/// only a fallback) wins over all of them.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class DatabaseSchemaAttribute(string schema) : Attribute
{
    /// <summary>Gets the schema name.</summary>
    public string Schema { get; } = schema;

    /// <summary>Gets or sets the namespace whose entities go into the schema. Required on the assembly; ignored on a class.</summary>
    public string? Namespace { get; set; }
}
