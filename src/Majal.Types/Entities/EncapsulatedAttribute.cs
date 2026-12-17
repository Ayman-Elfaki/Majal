using System;

namespace Majal;

/// <summary>
/// Generates a collection that only its entity changes: on a partial, get-only property such as
/// <c>[Encapsulated] public partial IReadOnlyList&lt;PricingTier&gt; Tiers { get; }</c>, Majal adds the private
/// <c>List&lt;PricingTier&gt; _tiers</c> the entity's methods change and implements the property over it.
/// </summary>
/// <remarks>
/// <c>IReadOnlyList&lt;T&gt;</c>, <c>IReadOnlyCollection&lt;T&gt;</c> and <c>IEnumerable&lt;T&gt;</c> are backed by a
/// <c>List&lt;T&gt;</c>, <c>IReadOnlySet&lt;T&gt;</c> by a <c>HashSet&lt;T&gt;</c>. With Majal's EF Core integration, a
/// collection of entities is a navigation, a collection of primitives (ids, strings, numbers, enums) a primitive
/// collection, and any other element (a record, a value object) is stored as one JSON column named after the
/// property, with a comparer that sees changes made in place. Explicit configuration wins.
/// </remarks>
[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class EncapsulatedAttribute : Attribute;
