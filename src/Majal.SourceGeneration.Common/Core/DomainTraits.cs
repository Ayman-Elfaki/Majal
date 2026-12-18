using Microsoft.CodeAnalysis;

namespace Majal.Common.Abstractions;

/// <summary>The Majal attributes a type carries. Read once with <see cref="DomainTraitReader.Read"/>.</summary>
[Flags]
public enum DomainTraits
{
    None = 0,
    Entity = 1 << 0,
    Aggregate = 1 << 1,
    Auditable = 1 << 2,
    SoftDeletable = 1 << 3,
    Sortable = 1 << 4,
    Translatable = 1 << 5,
    ValueObject = 1 << 6,
    Cached = 1 << 7,
    Timeline = 1 << 8,

    /// <summary>Traits that make a type an entity (and give it an <c>Id</c> if <c>[Entity]</c> is not present).</summary>
    EntityOrAggregate = Entity | Aggregate,

    /// <summary>Traits that only make sense on an entity or aggregate; without either, nothing is generated (MJ001).</summary>
    RequiresEntity = Auditable | SoftDeletable | Sortable | Translatable,

    /// <summary>All class-level entity and trait attributes handled by <c>DomainEntityGenerator</c>.</summary>
    ClassLevelTraits = Entity | Aggregate | Auditable | SoftDeletable | Sortable | Translatable | Timeline
}

/// <summary>
/// Metadata names of the attributes generators look for. The <c>`1</c> forms are the generic attributes. Kept in sync
/// with <c>Majal.Abstractions</c> by <c>ArchitectureTests</c>.
/// </summary>
public static class KnownAttributes
{
    public const string Namespace = "Majal";

    public const string Entity = "Majal.EntityAttribute";
    public const string EntityOfT = "Majal.EntityAttribute`1";
    public const string Aggregate = "Majal.AggregateAttribute";
    public const string AggregateOfT = "Majal.AggregateAttribute`1";
    public const string Auditable = "Majal.AuditableAttribute";
    public const string SoftDeletable = "Majal.SoftDeletableAttribute";
    public const string Sortable = "Majal.SortableAttribute";
    public const string Translatable = "Majal.TranslatableAttribute";
    public const string TranslatableOfT = "Majal.TranslatableAttribute`1";
    public const string ValueObject = "Majal.ValueObjectAttribute";
    public const string ValueObjectOfT = "Majal.ValueObjectAttribute`1";
    public const string ScopeKey = "Majal.ScopeKeyAttribute";
    public const string Cached = "Majal.CachedAttribute";
    public const string Timeline = "Majal.TimelineAttribute";
    public const string Module = "Majal.ModuleAttribute";
    public const string ModuleInternal = "Majal.ModuleInternalAttribute";
    public const string Settings = "Majal.SettingsAttribute";
    public const string Scoped = "Majal.ScopedAttribute";
    public const string ScopedOfT = "Majal.ScopedAttribute`1";
    public const string Singleton = "Majal.SingletonAttribute";
    public const string SingletonOfT = "Majal.SingletonAttribute`1";
    public const string Transient = "Majal.TransientAttribute";
    public const string TransientOfT = "Majal.TransientAttribute`1";

    public const string EntityOptions = "Majal.EntityOptionsAttribute";
    public const string AggregateOptions = "Majal.AggregateOptionsAttribute";
    public const string TranslatableOptions = "Majal.TranslatableOptionsAttribute";

    public static readonly IReadOnlyList<string> All =
    [
        Entity, EntityOfT, Aggregate, AggregateOfT, Auditable, SoftDeletable, Sortable, Translatable, TranslatableOfT,
        ValueObject, ValueObjectOfT, ScopeKey, Cached, Timeline, Module, ModuleInternal, Settings,
        Scoped, ScopedOfT, Singleton, SingletonOfT, Transient, TransientOfT,
        EntityOptions, AggregateOptions, TranslatableOptions
    ];
}

public static class DomainTraitReader
{
    /// <summary>The traits declared directly on <paramref name="symbol"/>.</summary>
    public static DomainTraits Read(ISymbol symbol)
    {
        var traits = DomainTraits.None;
        foreach (var attribute in symbol.GetAttributes()) traits |= TraitOf(attribute.AttributeClass);
        return traits;
    }

    /// <summary>
    /// The type itself or its nearest base type that declares <paramref name="trait"/>. Derived types of an entity
    /// are entities too.
    /// </summary>
    public static INamedTypeSymbol? FindInHierarchy(INamedTypeSymbol symbol, DomainTraits trait)
    {
        for (var current = symbol; current is not null; current = current.BaseType)
        {
            if ((Read(current) & trait) != 0) return current;
        }

        return null;
    }

    /// <summary>The attribute that declares <paramref name="trait"/> on <paramref name="symbol"/>, generic or not.</summary>
    public static AttributeData? GetAttribute(ISymbol symbol, DomainTraits trait) =>
        symbol.GetAttributes().FirstOrDefault(a => TraitOf(a.AttributeClass) == trait);

    public static DomainTraits TraitOf(INamedTypeSymbol? attributeClass)
    {
        if (attributeClass is not { ContainingNamespace: { Name: KnownAttributes.Namespace } ns } ||
            !ns.ContainingNamespace.IsGlobalNamespace)
            return DomainTraits.None;

        return attributeClass.Name switch
        {
            "EntityAttribute" => DomainTraits.Entity,
            "AggregateAttribute" => DomainTraits.Aggregate,
            "AuditableAttribute" => DomainTraits.Auditable,
            "SoftDeletableAttribute" => DomainTraits.SoftDeletable,
            "SortableAttribute" => DomainTraits.Sortable,
            "TranslatableAttribute" => DomainTraits.Translatable,
            "ValueObjectAttribute" => DomainTraits.ValueObject,
            "CachedAttribute" => DomainTraits.Cached,
            "TimelineAttribute" => DomainTraits.Timeline,
            _ => DomainTraits.None
        };
    }

    /// <summary>The first type argument of a generic Majal attribute (<c>[Entity&lt;int&gt;]</c>), if any.</summary>
    public static ITypeSymbol? TypeArgument(AttributeData? attribute) =>
        attribute?.AttributeClass is { TypeArguments.Length: > 0 } c ? c.TypeArguments[0] : null;
}
