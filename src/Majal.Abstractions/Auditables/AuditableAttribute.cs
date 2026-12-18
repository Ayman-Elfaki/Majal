using System;

namespace Majal;

/// <summary>
/// Marks an entity as auditable: generates <see cref="IAuditable.CreatedAt"/> and <see cref="IAuditable.UpdatedAt"/>,
/// which the EF Core interceptor stamps on save.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class AuditableAttribute : Attribute;
