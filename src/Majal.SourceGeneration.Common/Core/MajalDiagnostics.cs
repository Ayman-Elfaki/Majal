using Microsoft.CodeAnalysis;

namespace Majal.Common.Abstractions;

/// <summary>Everything Majal reports: MJ1xx for the domain, MJ2xx for values, MJ3xx for features, MJ4xx for modules.</summary>
public static class MajalDiagnostics
{
    public static readonly DiagnosticDescriptor NotPartial = Error("MJ100", "Type must be partial",
        "'{0}' must be partial so Majal can add its generated part");

    public static readonly DiagnosticDescriptor AggregateShape = Error("MJ101", "Aggregate must be closed or sealed",
        "'{0}' must be a 'closed partial record' with [State] records nested in it, or a 'sealed partial record' without a lifecycle");

    public static readonly DiagnosticDescriptor OpenProperty = Error("MJ102", "Aggregate property can be set from outside",
        "'{0}.{1}' must be '{{ get; private init; }}', so the aggregate only changes through its transitions");

    public static readonly DiagnosticDescriptor MissingId = Error("MJ103", "Aggregate has no id",
        "'{0}' needs a property 'Id' of an [Id] type");

    public static readonly DiagnosticDescriptor ColumnConflict = Error("MJ104", "States share a property name with different types",
        "'{0}' has a property '{1}' of different types in its states, which cannot share a column; rename one");

    public static readonly DiagnosticDescriptor StateShape = Error("MJ105", "State must be a sealed record of its aggregate",
        "State '{0}' must be a 'sealed partial record' that derives from '{1}'");

    public static readonly DiagnosticDescriptor DuplicateState = Error("MJ106", "State name used twice",
        "'{0}' has two states stored as '{1}'");

    public static readonly DiagnosticDescriptor UnmarkedDecision = Error("MJ107", "Decision method is not marked",
        "'{0}.{1}' decides the next state, so mark it [{2}], or make it private when it only helps another");

    public static readonly DiagnosticDescriptor MisplacedMarker = Error("MJ108", "Marker on the wrong kind of method",
        "'{0}.{1}' is marked [{2}], so it must be {3} method that returns a Decision of '{4}' or one of its states");

    public static readonly DiagnosticDescriptor ValueShape = Error("MJ200", "Value type has the wrong shape",
        "'{0}' must be a '{1}'");

    public static readonly DiagnosticDescriptor NoHandler = Error("MJ300", "Feature has no single handler",
        "Feature '{0}' needs exactly one static method marked [Handle] with an endpoint request, or [On<TEvent>]");

    public static readonly DiagnosticDescriptor Unguarded = Error("MJ301", "Endpoint does not say who may use it",
        "Request '{0}' needs [Authorize<TPolicy>], or [Public] when anyone may send it");

    public static readonly DiagnosticDescriptor LoadType = Error("MJ302", "[Load] needs an aggregate",
        "Parameter '{0}' must be an aggregate or one of its states");

    public static readonly DiagnosticDescriptor LoadId = Error("MJ303", "Cannot tell which id to load",
        "'{0}' needs exactly one property of type '{1}' to load '{2}', or [Load(Id = nameof(...))]");

    public static readonly DiagnosticDescriptor RequestShape = Error("MJ304", "Request must be a positional record",
        "Request '{0}' must be a sealed record whose fields are its constructor parameters");

    private static DiagnosticDescriptor Error(string id, string title, string message) =>
        new(id, title, message, "Majal", DiagnosticSeverity.Error, isEnabledByDefault: true);
}
