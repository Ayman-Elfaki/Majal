using Microsoft.CodeAnalysis;

namespace Majal.Generators.Sdk;

/// <summary>
/// Everything Majal reports: MJ1xx for the domain, MJ2xx for values, MJ3xx for features, MJ4xx for modules,
/// MJ5xx for workflows.
/// </summary>
/// <remarks>
/// What keeps code from being generated is reported by the generator: the compiler skips analyzers once a declaration is
/// wrong, and a missing generated type makes it wrong. Everything else is reported by an analyzer, so it can be
/// suppressed and fixed in the editor.
/// </remarks>
internal static class MajalDiagnostics
{
    public static readonly DiagnosticDescriptor NotPartial = Error("MJ100", "Type must be partial",
        "'{0}' must be partial so Majal can add its generated part");

    public static readonly DiagnosticDescriptor AggregateShape = Error("MJ101", "Aggregate must be closed or sealed",
        "'{0}' must be a 'closed partial record' with [State] records nested in it, or a 'sealed partial record' without a lifecycle; neither takes constructor parameters");

    public static readonly DiagnosticDescriptor OpenProperty = Error("MJ102", "Aggregate property can be set from outside",
        "'{0}.{1}' must be '{{ get; private init; }}', so the aggregate only changes through its transitions");

    public static readonly DiagnosticDescriptor MissingId = Error("MJ103", "Aggregate has no id",
        "'{0}' needs a property 'Id' of an [Id] type");

    public static readonly DiagnosticDescriptor ColumnConflict = Error("MJ104", "States share a property name with different types",
        "'{0}' has a property '{1}' of different types in its states, which cannot share a column; rename one");

    public static readonly DiagnosticDescriptor StateShape = Error("MJ105", "State must be a sealed record of its aggregate",
        "State '{0}' must be a 'sealed partial record' marked [State] that derives from '{1}', without constructor parameters");

    public static readonly DiagnosticDescriptor DuplicateState = Error("MJ106", "State name used twice",
        "'{0}' has two states stored as '{1}'");

    public static readonly DiagnosticDescriptor UnmarkedDecision = Error("MJ107", "Decision method is not marked",
        "'{0}.{1}' decides the next state, so mark it [{2}], or make it private when it only helps another");

    public static readonly DiagnosticDescriptor MisplacedMarker = Error("MJ108", "Marker on the wrong kind of method",
        "'{0}.{1}' is marked [{2}], so it must be {3} method that returns a Decision of '{4}' or one of its states");

    public static readonly DiagnosticDescriptor ReservedName = Error("MJ109", "Name is taken by the generated part",
        "'{0}' cannot have a member named '{1}', which Majal generates; choose another name");

    public static readonly DiagnosticDescriptor MutableData = Error("MJ110", "Aggregate holds data that can change or cannot be stored",
        "'{0}.{1}' is of type '{2}'; use a simple value, a value object, an id, a positional record of only those, or a ValueList<T> or NonEmptyList<T> of any of them without null items");

    public static readonly DiagnosticDescriptor LostField = Error("MJ111", "Aggregate field is not stored",
        "'{0}.{1}' is a field, which is lost when the aggregate is saved; make it a property '{{ get; private init; }}'");

    public static readonly DiagnosticDescriptor AcceptedByHand = Error("MJ112", "Decision made without checking invariants",
        "Accept '{0}' through Start, Become or Stay, which check its invariants");

    public static readonly DiagnosticDescriptor IdentityChanged = Error("MJ113", "Identity of an aggregate changed",
        "'{0}' cannot change on an existing '{1}': Majal finds, guards and wakes it by its id, version and deadline");

    public static readonly DiagnosticDescriptor DecisionDropped = Error("MJ114", "Decision is ignored",
        "This decision is ignored, so nothing changes and a refusal goes unnoticed; use it, or assign it to '_'");

    public static readonly DiagnosticDescriptor StateForgotten = Error("MJ115", "Switch forgets a case",
        "This switch over '{0}' does not handle {1}");

    public static readonly DiagnosticDescriptor RowWritten = Error("MJ116", "Row is written behind the aggregate's back",
        "'{0}' writes '{1}' without its transitions and invariants; go through the aggregate, or suppress this for maintenance work");

    public static readonly DiagnosticDescriptor WrongSignature = Error("MJ117", "Marked method has the wrong signature",
        "'{0}.{1}' is marked [{2}], so it must be {3}");

    public static readonly DiagnosticDescriptor UselessAttribute = Error("MJ118", "Attribute has no effect here",
        "[{0}] does nothing on '{1}'; it works only {2}");

    public static readonly DiagnosticDescriptor UncheckedState = Error("MJ119", "Method returns a state without a decision",
        "'{0}.{1}' returns a state whose invariants were not checked; return a Decision from Start, Become or Stay, or make it private");

    public static readonly DiagnosticDescriptor EntityShape = Error("MJ120", "Entity has the wrong shape",
        "Entity '{0}' must be a 'sealed partial record', not nested, whose data are all constructor parameters, with an 'Id' of an [Id] type and no entities of its own");

    public static readonly DiagnosticDescriptor EntitiesMisplaced = Error("MJ121", "Entities are held the wrong way",
        "'{0}.{1}' cannot hold entities like this: {2}");

    public static readonly DiagnosticDescriptor EntityShared = Error("MJ122", "Entity is held twice",
        "Entity '{0}' is in '{1}' and in '{2}', but its rows can only belong to one of them; use a type for each");

    public static readonly DiagnosticDescriptor Unhandled = new("MJ123", "Event is not handled",
        "Nothing follows '{0}'; handle it with [On<{0}>] or [Reacts<{0}>], mark it [Exposed] when another module does, or do not raise it",
        "Majal", DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ImpureService = Error("MJ124", "Domain service takes infrastructure",
        "[DomainService] '{0}' cannot take '{1}'; it takes other domain services, interfaces of your own and TimeProvider, or is a [Service]");

    public static readonly DiagnosticDescriptor ServiceShape = Error("MJ125", "Service cannot be registered",
        "'{0}' cannot be a service: {1}");

    public static readonly DiagnosticDescriptor PortTwice = Error("MJ127", "Port has two adapters",
        "'{0}' and '{1}' are both the adapter of '{2}', and only one would be used");

    public static readonly DiagnosticDescriptor ScopeKeyShape = Error("MJ128", "Scope key is in the wrong place",
        "'{0}.{1}' cannot be a [ScopeKey]: it must be a stored id or value object of the aggregate itself, not of one of its states");

    public static readonly DiagnosticDescriptor UniqueShape = Error("MJ129", "Property cannot be unique",
        "[Unique] on '{0}' does not work: {1}");

    /// <summary>Follows <see cref="NotPartial"/> into the editor: fixes are only offered for what an analyzer reports.</summary>
    public static readonly DiagnosticDescriptor CanBePartial = new("MJ150", "Type can be made partial", "'{0}' can be made partial",
        "Majal", DiagnosticSeverity.Hidden, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ValueShape = Error("MJ200", "Value type has the wrong shape",
        "'{0}' must be a '{1}'");

    public static readonly DiagnosticDescriptor EmptyId = Error("MJ201", "Id without a value",
        "This makes a '{0}' that identifies nothing; use '{0}.New()', or '{0}?' when there may be none");

    public static readonly DiagnosticDescriptor NoHandler = Error("MJ300", "Feature has no single handler",
        "Feature '{0}' needs exactly one static method marked [Handle] with an endpoint request or a [Job], or one marked [On<TEvent>] or [Reacts<TEvent>]");

    public static readonly DiagnosticDescriptor Unguarded = Error("MJ301", "Endpoint does not say who may use it",
        "Request '{0}' needs [Authorize<TPolicy>], or [Public] when anyone may send it");

    public static readonly DiagnosticDescriptor LoadType = Error("MJ302", "[Load] needs an aggregate",
        "Parameter '{0}' must be an aggregate or one of its states, or with a specification an IReadOnlyList or Batch of them");

    public static readonly DiagnosticDescriptor LoadId = Error("MJ303", "Cannot tell which id to load",
        "'{0}' needs exactly one property of type '{1}' to load '{2}', or [Load(Id = nameof(...))]");

    public static readonly DiagnosticDescriptor RequestShape = Error("MJ304", "Request must be a positional record",
        "'{0}' is read from a request, so it must be a record class whose data are all constructor parameters");

    public static readonly DiagnosticDescriptor GetDecides = Error("MJ305", "GET changes something",
        "'{0}' answers GET, which only reads, so its decision would never be saved; use another method or return the data");

    public static readonly DiagnosticDescriptor SameRoute = Error("MJ306", "Two endpoints answer the same request",
        "'{0}' and '{1}' both answer {2} {3}");

    public static readonly DiagnosticDescriptor RouteParameter = Error("MJ307", "Route parameter is not read",
        "The route of '{0}' has a parameter '{1}', but the request has no such field");

    public static readonly DiagnosticDescriptor PublicAndGuarded = Error("MJ308", "Endpoint is both public and guarded",
        "Request '{0}' has [Public] and [Authorize<TPolicy>]; keep one (until then only the policies count)");

    public static readonly DiagnosticDescriptor SeveralTriggers = Error("MJ309", "Feature has several triggers",
        "Feature '{0}' needs exactly one trigger, a request with one verb, one [Job], one [On<TEvent>] or one [Reacts<TEvent>]; the others are ignored");

    public static readonly DiagnosticDescriptor LoadVersion = Error("MJ310", "Cannot tell which version to check",
        "'{0}' has no property '{1}' that holds a version, a 'long' or 'long?'");

    public static readonly DiagnosticDescriptor PolicyWithoutResource = Error("MJ311", "Policy has nothing to decide about",
        "'{0}' decides about '{1}', so '{2}' has to [Load] one into its handler, by an id that is not optional; until then nobody is allowed");

    public static readonly DiagnosticDescriptor SameFeatureName = Error("MJ312", "Two features have one name",
        "Module '{0}' has two features named '{1}', which would be one operation to its clients, or share the work that waits for them; rename one");

    public static readonly DiagnosticDescriptor PolicyResource = Error("MJ313", "Policy decides about something that is not an aggregate",
        "Policy '{0}' decides about '{1}', which is not an [Aggregate]; a state is only looked at once the caller is allowed");

    public static readonly DiagnosticDescriptor JobShape = Error("MJ314", "Job input is not a record",
        "Job input '{0}' must be a 'partial record' that is a class and has no type parameters");

    public static readonly DiagnosticDescriptor NotQueueable = Error("MJ315", "Input cannot wait in a queue",
        "'{0}' runs in the background, so its input waits as JSON, but '{1}.{2}' is of type '{3}'; use simple values, value objects, ids, entities, positional records of only those, and a ValueList<T>, NonEmptyList<T> or EntityList<T> of any of them without null items, all as constructor parameters");

    public static readonly DiagnosticDescriptor BadSchedule = Error("MJ316", "Job cannot run on its schedule",
        "Job '{0}' cannot run by itself: {1}");

    public static readonly DiagnosticDescriptor GetSchedules = Error("MJ317", "GET asks for work in the background",
        "'{0}' answers GET, which commits nothing, so its jobs would never go out; use another method");

    public static readonly DiagnosticDescriptor SpecificationShape = Error("MJ318", "Specification does not fit",
        "Specification '{0}' cannot load '{1}': {2}");

    public static readonly DiagnosticDescriptor ListShape = Error("MJ319", "List is loaded without a limit",
        "'{0}' cannot be loaded like this: {1}");

    public static readonly DiagnosticDescriptor OutsideModule = Error("MJ400", "Not in any module",
        "'{0}' is in the namespace of no [Module], so the application would not have it");

    public static readonly DiagnosticDescriptor SharedNamespace = Error("MJ401", "Two modules own one namespace",
        "'{0}' and '{1}' are both in namespace '{2}'; give each its own");

    public static readonly DiagnosticDescriptor SharedModuleName = Error("MJ402", "Two modules have one name",
        "'{0}' and '{1}' are both named '{2}', so they would share a database schema");

    public static readonly DiagnosticDescriptor UndeclaredDependency = Error("MJ403", "Module uses another without saying so",
        "Module '{0}' uses '{1}' of module '{2}'; add [DependsOn<{2}>] to it");

    public static readonly DiagnosticDescriptor NotExposed = Error("MJ404", "Type is private to its module",
        "'{0}' is private to module '{2}', so '{1}' cannot use it; mark it [Exposed] when it is meant for others");

    public static readonly DiagnosticDescriptor DependencyCycle = Error("MJ405", "Modules depend on each other",
        "Module '{0}' depends on itself through {1}");

    public static readonly DiagnosticDescriptor WorkflowShape = Error("MJ500", "Workflow has no states",
        "Workflow '{0}' must be a 'closed partial record' with a [State] record for each of its steps");

    public static readonly DiagnosticDescriptor StepShape = Error("MJ501", "Step has the wrong shape",
        "'{0}.{1}' is a step of a workflow, so it must be {2}");

    public static readonly DiagnosticDescriptor Correlation = Error("MJ502", "Cannot tell which workflow an event is about",
        "To find its '{0}', '{1}' needs exactly one property of type '{2}'; when it has several, name one like [On<{1}>(Id = nameof(...))], and the same everywhere");

    public static readonly DiagnosticDescriptor MixedTriggers = Error("MJ503", "Event is followed in two ways",
        "'{0}' follows '{1}' with [On] and with [Reacts]; use one, since the event would come twice");

    public static readonly DiagnosticDescriptor RepeatedStep = Error("MJ504", "Two steps for one thing",
        "'{0}' has two steps for '{1}'; keep one that decides between them");

    public static readonly DiagnosticDescriptor BadTimeout = Error("MJ505", "Timeout makes no sense",
        "'{0}' cannot be a [Timeout]: {1}");

    public static readonly DiagnosticDescriptor Unanswered = Error("MJ506", "State does not say what an event means",
        "'{0}' follows '{1}', but its state '{2}' does not say what that means there; add a step for it, or [Ignores<{1}>]");

    public static readonly DiagnosticDescriptor WaitsForever = new("MJ507", "Workflow may wait forever",
        "'{0}' may stay in '{1}' forever if nothing happens; give it a [Timeout], or mark the state 'Final = true' when it may stay there",
        "Majal", DiagnosticSeverity.Warning, isEnabledByDefault: true);

    private static DiagnosticDescriptor Error(string id, string title, string message) =>
        new(id, title, message, "Majal", DiagnosticSeverity.Error, isEnabledByDefault: true);
}
