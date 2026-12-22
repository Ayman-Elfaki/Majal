using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Generators;

/// <summary>Checks how aggregates, values, features and modules are declared.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DeclarationAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
    [
        MajalDiagnostics.OpenProperty, MajalDiagnostics.UnmarkedDecision, MajalDiagnostics.MisplacedMarker, MajalDiagnostics.MutableData,
        MajalDiagnostics.LostField, MajalDiagnostics.WrongSignature, MajalDiagnostics.UselessAttribute, MajalDiagnostics.UncheckedState,
        MajalDiagnostics.CanBePartial, MajalDiagnostics.Unguarded, MajalDiagnostics.GetDecides, MajalDiagnostics.SameRoute,
        MajalDiagnostics.RouteParameter, MajalDiagnostics.PublicAndGuarded, MajalDiagnostics.SeveralTriggers, MajalDiagnostics.OutsideModule, MajalDiagnostics.SharedNamespace, MajalDiagnostics.SharedModuleName,
    ];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterCompilationStartAction(start =>
        {
            // Read once per compilation, and only when a type asks for it.
            var contents = new Lazy<Contents>(() => Contents.Of(start.Compilation));
            start.RegisterSymbolAction(c => CheckType(c, (INamedTypeSymbol)c.Symbol, contents), SymbolKind.NamedType);
            start.RegisterSymbolAction(c => CheckMethod(c, (IMethodSymbol)c.Symbol), SymbolKind.Method);
        });
    }

    private static void CheckType(SymbolAnalysisContext context, INamedTypeSymbol type, Lazy<Contents> contents)
    {
        var isAggregate = type.HasMajalAttribute("AggregateAttribute");
        var isFeature = type.HasMajalAttribute("FeatureAttribute");
        var isState = type.HasMajalAttribute("StateAttribute");
        var isValue = TypeFacts.PrimitiveOf(type) is not null;
        var isModule = type.HasMajalAttribute("ModuleAttribute");

        if ((isAggregate || isFeature || isState || isValue || isModule)
            && PartialDeclarations.FindNonPartial(type, context.CancellationToken) is { } nonPartial && SymbolEqualityComparer.Default.Equals(type, nonPartial))
            context.Report(MajalDiagnostics.CanBePartial, type, type.Name);

        if (isState && !(type.ContainingType?.HasMajalAttribute("AggregateAttribute") ?? false))
            context.Report(MajalDiagnostics.UselessAttribute, type, "State", type.Name, "on a record nested in an [Aggregate]");
        if (FeatureModel.EndpointOf(type) is { } endpoint && !(type.ContainingType?.HasMajalAttribute("FeatureAttribute") ?? false))
            context.Report(MajalDiagnostics.UselessAttribute, type, endpoint.AttributeClass!.Name.Replace("Attribute", ""), type.Name, "on a record nested in a [Feature]");

        if (isAggregate || (isState && type.ContainingType is not null)) CheckAggregate(context, type, isAggregate ? type : type.ContainingType!);
        if (isFeature) CheckFeature(context, type, contents.Value);
        if (isModule) CheckModule(context, type, contents.Value);
        if ((isAggregate || isFeature) && ModuleNamespaces.OwnerOf(NamespaceOf(type), contents.Value.Modules.Select(m => NamespaceOf(m))) is null)
            context.Report(MajalDiagnostics.OutsideModule, type, type.Name);
        foreach (var marker in new[] { "NormalizeAttribute", "ValidateAttribute", "RespondAttribute" })
        {
            foreach (var second in type.Own<IMethodSymbol>().Where(m => m.HasMajalAttribute(marker)).Skip(1))
                context.Report(MajalDiagnostics.UselessAttribute, second, marker.Replace("Attribute", ""), second.Name, "once in a type");
        }
    }

    private static void CheckAggregate(SymbolAnalysisContext context, INamedTypeSymbol type, INamedTypeSymbol aggregate)
    {
        foreach (var property in type.Own<IPropertySymbol>().Where(AggregateModel.IsStored))
        {
            if (property.SetMethod is not { IsInitOnly: true, DeclaredAccessibility: Accessibility.Private })
                context.Report(MajalDiagnostics.OpenProperty, property, type.Name, property.Name);
            if (!IsStorable(property.Type))
                context.Report(MajalDiagnostics.MutableData, property, type.Name, property.Name, property.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
        }

        foreach (var field in type.Own<IFieldSymbol>().Where(f => !f.IsStatic && !f.IsConst))
            context.Report(MajalDiagnostics.LostField, field, type.Name, field.Name);

        foreach (var method in type.Own<IMethodSymbol>().Where(m => m.MethodKind == MethodKind.Ordinary))
        {
            var decides = Signatures.IsMajal(method.ReturnType, "Decision") && IsStateOf(Signatures.DecidedState(method.ReturnType), aggregate);
            var expected = method.IsStatic ? "Factory" : "Transition";
            var isMarked = false;
            foreach (var marker in new[] { "Factory", "Transition" }.Where(m => method.HasMajalAttribute(m + "Attribute")))
            {
                isMarked = true;
                if (!decides || marker != expected)
                    context.Report(MajalDiagnostics.MisplacedMarker, method, type.Name, method.Name, marker, marker == "Factory" ? "a static" : "an instance", aggregate.Name);
            }

            if (isMarked || method.DeclaredAccessibility == Accessibility.Private) continue;
            if (decides) context.Report(MajalDiagnostics.UnmarkedDecision, method, type.Name, method.Name, expected);
            if (IsStateOf(method.ReturnType, aggregate)) context.Report(MajalDiagnostics.UncheckedState, method, type.Name, method.Name);
        }
    }

    private static bool IsStateOf(ITypeSymbol? type, INamedTypeSymbol aggregate) =>
        SymbolEqualityComparer.Default.Equals(type, aggregate) || SymbolEqualityComparer.Default.Equals(type?.BaseType, aggregate);

    /// <summary>Whether a value can neither be changed behind the aggregate's back nor fail to be stored.</summary>
    private static bool IsStorable(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { TypeArguments: { Length: 1 } items } && (Signatures.IsMajal(type, "ValueList") || Signatures.IsMajal(type, "NonEmptyList")))
        {
            type = items[0];
            if (type.NullableAnnotation == NullableAnnotation.Annotated) return false;
        }

        return IsSimple(type) || IsFlatRecord(type);
    }

    private static bool IsSimple(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable) type = nullable.TypeArguments[0];
        // The compiler already reports a type that does not exist.
        return type.TypeKind is TypeKind.Error or TypeKind.Enum
               || type.SpecialType is >= SpecialType.System_Boolean and <= SpecialType.System_String or SpecialType.System_DateTime
               || type.ToDisplayString().TrimEnd('?') is "System.Guid" or "System.DateTimeOffset" or "System.DateOnly" or "System.TimeOnly" or "System.TimeSpan" or "System.Uri"
               || (type is INamedTypeSymbol named && TypeFacts.PrimitiveOf(named) is not null);
    }

    /// <summary>EF Core cannot build a record that holds another record or a list.</summary>
    private static bool IsFlatRecord(ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol { IsRecord: true, IsReferenceType: true } record || FeatureModel.AggregateOf(record) is not null) return false;
        var parameters = TypeFacts.PrimaryConstructor(record)?.Parameters ?? [];
        var stored = record.GetMembers().OfType<IPropertySymbol>().Where(AggregateModel.IsStored).ToList();
        return stored.Count > 0 && stored.All(p => p.SetMethod is null or { IsInitOnly: true } && parameters.Any(q => q.Name == p.Name) && IsSimple(p.Type));
    }

    private static void CheckFeature(SymbolAnalysisContext context, INamedTypeSymbol type, Contents contents)
    {
        var triggers = type.GetTypeMembers().SelectMany(FeatureModel.EndpointsOf)
            .Concat(type.GetMembers().OfType<IMethodSymbol>().SelectMany(m => m.GetAttributes()).Where(a => Signatures.IsMajal(a.AttributeClass, "OnAttribute")));
        if (triggers.Count() > 1) context.Report(MajalDiagnostics.SeveralTriggers, type, type.Name);

        if (FeatureModel.Extract(type, new Diagnostics(), context.CancellationToken) is not { Endpoint: { } endpoint } model) return;
        var request = type.GetTypeMembers().First(t => FeatureModel.EndpointOf(t) is not null);

        if (endpoint.Policies.Count == 0 && !endpoint.IsPublic) context.Report(MajalDiagnostics.Unguarded, request, request.Name);
        if (endpoint.Policies.Count > 0 && request.HasMajalAttribute("PublicAttribute")) context.Report(MajalDiagnostics.PublicAndGuarded, request, request.Name);
        if (endpoint.Method == "GET" && model.Result.Kind == ResultKind.Decision) context.Report(MajalDiagnostics.GetDecides, type, type.Name);
        foreach (var parameter in Contents.ParametersOf(endpoint.Route))
        {
            if (!endpoint.Fields.Any(f => string.Equals(f.Name, parameter, StringComparison.OrdinalIgnoreCase)))
                context.Report(MajalDiagnostics.RouteParameter, request, type.Name, parameter);
        }

        var other = contents.Routes[Contents.KeyOf(endpoint)].FirstOrDefault(t => !SymbolEqualityComparer.Default.Equals(t, type));
        if (other is not null) context.Report(MajalDiagnostics.SameRoute, request, type.Name, other.Name, endpoint.Method, endpoint.Route);
    }

    private static void CheckModule(SymbolAnalysisContext context, INamedTypeSymbol type, Contents contents)
    {
        foreach (var other in contents.Modules.Where(m => !SymbolEqualityComparer.Default.Equals(m, type)))
        {
            if (NamespaceOf(other) == NamespaceOf(type)) context.Report(MajalDiagnostics.SharedNamespace, type, type.Name, other.Name, NamespaceOf(type));
            else if (NameOf(other) == NameOf(type)) context.Report(MajalDiagnostics.SharedModuleName, type, type.Name, other.Name, NameOf(type));
        }

        string NameOf(INamedTypeSymbol module) => ModuleModel.Extract(module, new Diagnostics(), context.CancellationToken).Name;
    }

    private static void CheckMethod(SymbolAnalysisContext context, IMethodSymbol method)
    {
        var type = method.ContainingType;
        var isFeature = type.HasMajalAttribute("FeatureAttribute");
        var isAggregate = type.HasMajalAttribute("AggregateAttribute") || type.HasMajalAttribute("StateAttribute");
        var value = TypeFacts.PrimitiveOf(type);

        foreach (var name in method.GetAttributes().Where(a => a.AttributeClass?.ContainingNamespace?.ToDisplayString() == nameof(Majal)).Select(a => a.AttributeClass!.Name).Distinct())
        {
            var (belongs, where, fits, shape) = name switch
            {
                "FactoryAttribute" or "TransitionAttribute" => (isAggregate, "in an [Aggregate] or its states", true, ""),
                "InvariantAttribute" => (isAggregate, "in an [Aggregate] or its states", Signatures.IsInvariant(method), "an instance method without parameters that returns 'Refused?'"),
                "RuleAttribute" => (value is not null, "in a value object", value is null || Signatures.IsRule(method, value), "a static method that takes the raw value and returns 'Refused?'"),
                "NormalizeAttribute" => (value is not null, "in a value object", value is null || Signatures.IsNormalizer(method, value), "a static method that takes the raw value and returns it cleaned"),
                // Without a request the event's method handles, and one marked [Handle] would never run.
                "HandleAttribute" => (isFeature && (RequestOf(type) is not null || !type.GetMembers().Any(m => m.HasMajalAttribute("OnAttribute"))), "in a [Feature] with an endpoint request", true, ""),
                "OnAttribute" => (isFeature, "in a [Feature]", true, ""),
                "ValidateAttribute" => (isFeature, "in a [Feature] with an endpoint request", RequestOf(type) is not { } request || Signatures.IsValidator(method, request), "a static method that takes the request and returns 'IEnumerable<Invalid>'"),
                "RespondAttribute" => (isFeature, "in a [Feature]", HandlerOf(type) is not { } handler || Signatures.IsResponder(method, handler), "a static method that takes the state the handler decided on and returns the response, not a task"),
                _ => (true, "", true, ""),
            };
            if (name == "ValidateAttribute" && RequestOf(type) is null) belongs = false;
            if (!belongs) context.Report(MajalDiagnostics.UselessAttribute, method, name.Replace("Attribute", ""), method.Name, where);
            else if (!fits) context.Report(MajalDiagnostics.WrongSignature, method, type.Name, method.Name, name.Replace("Attribute", ""), shape);
        }

        foreach (var parameter in method.Parameters.Where(p => p.HasMajalAttribute("LoadAttribute")))
        {
            if (!method.HasMajalAttribute("HandleAttribute") && !method.HasMajalAttribute("OnAttribute"))
                context.Report(MajalDiagnostics.UselessAttribute, parameter, "Load", parameter.Name, "on a parameter of a [Handle] or [On<TEvent>] method");
        }
    }

    private static INamedTypeSymbol? RequestOf(INamedTypeSymbol feature) => feature.GetTypeMembers().FirstOrDefault(t => FeatureModel.EndpointOf(t) is not null);

    private static IMethodSymbol? HandlerOf(INamedTypeSymbol feature) => feature.GetMembers().OfType<IMethodSymbol>()
        .FirstOrDefault(m => m.HasMajalAttribute("HandleAttribute") || m.HasMajalAttribute("OnAttribute"));

    private static string NamespaceOf(INamedTypeSymbol type) => type.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : "";

    /// <summary>What types have to be compared with: the modules and the routes of the compilation.</summary>
    private sealed record Contents(IReadOnlyList<INamedTypeSymbol> Modules, ILookup<string, INamedTypeSymbol> Routes)
    {
        public static Contents Of(Compilation compilation)
        {
            var types = Source.AllTypes(compilation.Assembly.GlobalNamespace).ToList();
            var routes = types.Where(t => t.HasMajalAttribute("FeatureAttribute"))
                .Select(t => (Type: t, FeatureModel.Extract(t, new Diagnostics(), default)?.Endpoint))
                .Where(t => t.Endpoint is not null);
            return new Contents([.. types.Where(t => t.HasMajalAttribute("ModuleAttribute"))], routes.ToLookup(t => KeyOf(t.Endpoint!), t => t.Type));
        }

        /// <summary>Two routes are the same when they differ only in the names of their parameters.</summary>
        public static string KeyOf(EndpointModel endpoint) =>
            endpoint.Method + " " + Parameter.Replace(endpoint.Route.Trim('/').ToLowerInvariant(), m => "{" + m.Groups[2].Value + "}");

        public static IEnumerable<string> ParametersOf(string route) => Parameter.Matches(route).Cast<Match>().Select(m => m.Groups[1].Value);

        private static readonly Regex Parameter = new(@"\{\*{0,2}(\w+)([^}]*)\}", RegexOptions.CultureInvariant);
    }
}
