using System;

namespace Majal;

/// <summary>
/// Keeps an enum stored as its number. With EF Core, Majal stores every enum property as its member name (a column as
/// wide as the longest name), so that a dump reads on its own and reordering the members cannot change stored data. Put
/// this on the enum, to keep all its properties numeric, or on one property.
/// </summary>
/// <remarks>
/// <c>[Flags]</c> enums are always stored as numbers, and an explicit <c>HasConversion</c> always wins.
/// </remarks>
[AttributeUsage(AttributeTargets.Enum | AttributeTargets.Property | AttributeTargets.Field, Inherited = false)]
public sealed class StoredAsNumberAttribute : Attribute;
