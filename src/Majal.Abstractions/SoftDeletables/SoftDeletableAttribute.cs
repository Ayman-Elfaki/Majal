using System;

namespace Majal;

/// <summary>
/// Marks an entity as soft-deletable: generates <see cref="ISoftDeletable.DeletedAt"/>, <c>Delete</c> and
/// <c>Restore</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SoftDeletableAttribute : Attribute;
