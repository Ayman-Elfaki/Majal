using System;

namespace Majal;

/// <summary>
/// Stores a string property encrypted, such as an API key a user enters. With EF Core and ASP.NET Core Data Protection,
/// the column holds the value protected with a purpose of its own, so a ciphertext only opens as the property it was
/// made for, and the property reads as plain text.
/// </summary>
/// <remarks>
/// The ciphertext differs on every save, so the column can't be searched, compared or indexed by its value.
/// </remarks>
[AttributeUsage(AttributeTargets.Property, Inherited = true)]
public sealed class ProtectedAttribute : Attribute
{
    /// <summary>
    /// Gets or sets the purpose the value is protected with. Defaults to <c>&lt;Entity&gt;.&lt;Property&gt;</c>; set it to keep
    /// existing data readable after renaming the entity or the property.
    /// </summary>
    public string? Purpose { get; set; }
}
