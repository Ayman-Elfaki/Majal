using System;

namespace Majal;

/// <summary>
/// Marks a string property that a free-text search looks in. With EF Core, <c>query.Search(term)</c> keeps the rows
/// where any marked property contains the term (as a <c>LIKE</c> with the wildcards in the term escaped), so a term finds
/// the same rows on every screen that lists the entity.
/// </summary>
[AttributeUsage(AttributeTargets.Property, Inherited = true)]
public sealed class SearchableAttribute : Attribute;
