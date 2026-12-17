using System;

namespace Majal;

/// <summary>
/// Marks an entity as sortable: generates <see cref="ISortable.SortOrder"/> and <see cref="ISortable.MoveTo"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SortableAttribute : Attribute;
