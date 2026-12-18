using System;

namespace Majal;

/// <summary>
/// Gives an entity an append-only lifecycle timeline: a generated <see cref="ITimelined.Timeline"/> and a
/// <c>Log(at, event, note, actor)</c> method that appends to it. The EF Core integration stores the timeline as one
/// JSON column.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class TimelineAttribute : Attribute;
