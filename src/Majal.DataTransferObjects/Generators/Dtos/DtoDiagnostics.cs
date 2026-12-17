using Microsoft.CodeAnalysis;

namespace Majal.Generators.Dtos;

/// <summary>Diagnostics the DTO generator reports. Every skipped member or method is reported; nothing is dropped silently.</summary>
internal static class DtoDiagnostics
{
    private const string Category = "Majal.Dto";

    public static readonly DiagnosticDescriptor TypeMustBePartial = new(
        id: "MJ008",
        title: "The type must be partial",
        messageFormat: "'{0}' must be declared partial for Majal to generate [{1}] code into it",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Majal adds members through another partial declaration, so the target and every type it is nested in must be partial.");

    public static readonly DiagnosticDescriptor NoFactoryMethod = new(
        id: "MJ101",
        title: "The DTO's source type has no factory method",
        messageFormat: "'{0}' has no static '{1}' method returning '{0}', so '{2}' can't be generated",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "DTO properties come from the source type's factory method parameters. Add the method, set FactoryMethod, or make the type abstract with derived types that have one.");

    public static readonly DiagnosticDescriptor UnsupportedParameter = new(
        id: "MJ102",
        title: "A factory parameter can't be carried by a DTO",
        messageFormat: "Parameter '{0}' of '{1}.{2}' has type '{3}', which a DTO can't carry ({4}); '{5}' leaves it out",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A DTO carries scalars, value objects, entities with a factory method and aggregates (as their id). Other parameters are left out of the DTO and become parameters of ToEntity.");

    public static readonly DiagnosticDescriptor Cycle = new(
        id: "MJ103",
        title: "Nested DTOs form a cycle",
        messageFormat: "'{0}' can't map '{1}' in FromEntity or Projection: the nested DTOs form a cycle ({2}). Leave the member out with [DtoIgnore] or carry it as an id with [DtoMember(\"{1}\", AsId = true)].",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NestedDtoCollision = new(
        id: "MJ104",
        title: "Two nested DTOs would have the same name",
        messageFormat: "The nested DTO '{0}' would be generated twice next to '{1}', for '{2}' and '{3}'. Declare one with [DtoFor<T>], or give one root DTO a Prefix.",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnmappedProperty = new(
        id: "MJ105",
        title: "A DTO property has no source member",
        messageFormat: "'{0}.{1}' has no source member on '{2}'. Use [DtoMember(\"{1}\", MapFrom = \"...\")] or [DtoIgnore(\"{1}\")].",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "FromEntity and Projection read every DTO property from the source. A property without a matching member would otherwise be filled with default values at run time.");

    public static readonly DiagnosticDescriptor AmbiguousNestedDto = new(
        id: "MJ106",
        title: "More than one declared DTO fits a nested type",
        messageFormat: "More than one declared DTO maps '{0}' ({1}), so '{2}' uses a generated one. Pick one with [DtoMember(\"{3}\", Dto = typeof(...))].",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnknownConfigurationMember = new(
        id: "MJ107",
        title: "DTO configuration names a member that doesn't exist",
        messageFormat: "[{0}] on '{1}' names '{2}', which {3}",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ToEntityParameters = new(
        id: "MJ108",
        title: "ToEntity takes parameters the DTO can't supply",
        messageFormat: "'{0}.{1}' takes {2} because the DTO can't supply them",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor PolymorphicStructNotSupported = new(
        id: "MJ109",
        title: "Polymorphic DTOs cannot be structs",
        messageFormat: "'{0}' cannot be a struct because '{1}' is abstract and generates an abstract polymorphic base DTO; use a class or record",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);
}
