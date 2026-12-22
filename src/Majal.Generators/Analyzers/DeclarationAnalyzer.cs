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
        MajalDiagnostics.EntityShared, MajalDiagnostics.Unhandled, MajalDiagnostics.ImpureService, MajalDiagnostics.PortTwice, MajalDiagnostics.ScopeKeyShape,
        MajalDiagnostics.PolicyWithoutResource, MajalDiagnostics.SameFeatureName, MajalDiagnostics.PolicyResource,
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
        var isEntity = type.HasMajalAttribute("EntityAttribute");
        var isRepository = type.HasMajalAttribute("RepositoryAttribute");
        var isService = type.HasMajalAttribute("ServiceAttribute") || type.HasMajalAttribute("DomainServiceAttribute") || type.HasMajalAttribute("AdapterAttribute");

        if ((isAggregate || isFeature || isState || isValue || isModule || isEntity || isRepository)
            && PartialDeclarations.FindNonPartial(type, context.CancellationToken) is { } nonPartial && SymbolEqualityComparer.Default.Equals(type, nonPartial))
            context.Report(MajalDiagnostics.CanBePartial, type, type.Name);

        if (isState && !(type.ContainingType?.HasMajalAttribute("AggregateAttribute") ?? false))
            context.Report(MajalDiagnostics.UselessAttribute, type, "State", type.Name, "on a record nested in an [Aggregate]");
        if (FeatureModel.EndpointOf(type) is { } endpoint && !(type.ContainingType?.HasMajalAttribute("FeatureAttribute") ?? false))
            context.Report(MajalDiagnostics.UselessAttribute, type, endpoint.AttributeClass!.Name.Replace("Attribute", ""), type.Name, "on a record nested in a [Feature]");

        if (type.HasMajalAttribute("AuditableAttribute") && !isAggregate) context.Report(MajalDiagnostics.UselessAttribute, type, "Auditable", type.Name, "on an [Aggregate]");
        foreach (var property in type.Own<IPropertySymbol>().Where(p => p.HasMajalAttribute("ScopeKeyAttribute")))
        {
            if (!isAggregate || !AggregateModel.IsStored(property) || property.Name == "Id" || TypeFacts.Of(property.Type).Kind != ValueKind.ValueObject)
                context.Report(MajalDiagnostics.ScopeKeyShape, property, type.Name, property.Name);
        }

        if (isEntity) CheckEntity(context, type, contents.Value);
        if (type.HasMajalAttribute("DomainServiceAttribute")) CheckDomainService(context, type);
        foreach (var port in Contents.PortsOf(type))
        {
            var other = contents.Value.Adapters[port].FirstOrDefault(t => !SymbolEqualityComparer.Default.Equals(t, type));
            if (other is not null) context.Report(MajalDiagnostics.PortTwice, type, type.Name, other.Name, port.Name);
        }

        if (type.TypeKind == TypeKind.Class)
        {
            foreach (var resource in FeatureModel.ResourcesOf(type).Where(r => r is not ITypeParameterSymbol && !r.HasMajalAttribute("AggregateAttribute")))
                context.Report(MajalDiagnostics.PolicyResource, type, type.Name, resource.Name);
        }

        if (type is { IsAbstract: false, TypeKind: TypeKind.Class or TypeKind.Struct } && type.Implements("IDomainEvent") && !ModuleBoundaryAnalyzer.IsExposed(type)
            && contents.Value.OwnerOf(type) is not null && !contents.Value.Followed.Contains(type))
            context.Report(MajalDiagnostics.Unhandled, type, type.Name);

        if (isAggregate || (isState && type.ContainingType is not null)) CheckAggregate(context, type, isAggregate ? type : type.ContainingType!);
        if (isFeature) CheckFeature(context, type, contents.Value);
        if (isModule) CheckModule(context, type, contents.Value);
        if ((isAggregate || isFeature || isRepository || isService) && contents.Value.OwnerOf(type) is null)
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

    private static void CheckEntity(SymbolAnalysisContext context, INamedTypeSymbol type, Contents contents)
    {
        foreach (var property in type.Own<IPropertySymbol>().Concat(Positional(type)).Where(p => !IsStorable(p.Type)))
            context.Report(MajalDiagnostics.MutableData, property, type.Name, property.Name, property.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));

        var owners = contents.Owners[type].ToList();
        if (owners.Count > 1) context.Report(MajalDiagnostics.EntityShared, type, type.Name, owners[0], owners[1]);
    }

    /// <summary>The properties that a record gets from its constructor, which count as implicit.</summary>
    private static IEnumerable<IPropertySymbol> Positional(INamedTypeSymbol type) =>
        TypeFacts.PrimaryConstructor(type)?.Parameters.SelectMany(p => type.GetMembers(p.Name).OfType<IPropertySymbol>()).Where(p => p.IsImplicitlyDeclared) ?? [];

    private static void CheckDomainService(SymbolAnalysisContext context, INamedTypeSymbol type)
    {
        foreach (var parameter in type.InstanceConstructors.SelectMany(c => c.Parameters))
        {
            var isDomain = parameter.Type.TypeKind == TypeKind.Error
                || parameter.Type.ToDisplayString() == "System.TimeProvider"
                || parameter.Type.HasMajalAttribute("DomainServiceAttribute")
                || Signatures.IsMajal(parameter.Type, "IRepository")
                || (parameter.Type.TypeKind == TypeKind.Interface && Source.UsesMajal(parameter.Type.ContainingAssembly, context.Compilation));
            if (!isDomain) context.Report(MajalDiagnostics.ImpureService, parameter, type.Name, parameter.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
        }
    }

    private static bool IsStateOf(ITypeSymbol? type, INamedTypeSymbol aggregate) =>
        SymbolEqualityComparer.Default.Equals(type, aggregate) || SymbolEqualityComparer.Default.Equals(type?.BaseType, aggregate);

    /// <summary>Whether a value can neither be changed behind the aggregate's back nor fail to be stored.</summary>
    private static bool IsStorable(ITypeSymbol type)
    {
        // Where these belong is up to the generator, which cannot do without knowing.
        if (Signatures.IsMajal(type, "EntityList") || Signatures.IsMajal(type, "AppendOnly")) return true;
        return IsStorable(type, []);
    }

    private static bool IsStorable(ITypeSymbol type, List<ITypeSymbol> path)
    {
        if (type is INamedTypeSymbol { TypeArguments: { Length: 1 } items } && (Signatures.IsMajal(type, "ValueList") || Signatures.IsMajal(type, "NonEmptyList")))
        {
            type = items[0];
            if (type.NullableAnnotation == NullableAnnotation.Annotated) return false;
        }

        return IsSimple(type) || IsRecordOfValues(type, path);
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

    /// <summary>A positional record of values that are storable themselves. One that contains itself has no end.</summary>
    private static bool IsRecordOfValues(ITypeSymbol type, List<ITypeSymbol> path)
    {
        if (type is not INamedTypeSymbol { IsRecord: true, IsReferenceType: true } record || FeatureModel.AggregateOf(record) is not null || record.HasMajalAttribute("EntityAttribute")
            || path.Contains(record, SymbolEqualityComparer.Default)) return false;
        var parameters = TypeFacts.PrimaryConstructor(record)?.Parameters ?? [];
        var stored = record.GetMembers().OfType<IPropertySymbol>().Where(AggregateModel.IsStored).ToList();
        return stored.Count > 0 && stored.All(p => p.SetMethod is null or { IsInitOnly: true } && parameters.Any(q => q.Name == p.Name) && IsStorable(p.Type, [.. path, record]));
    }

    private static void CheckFeature(SymbolAnalysisContext context, INamedTypeSymbol type, Contents contents)
    {
        var triggers = type.GetTypeMembers().SelectMany(FeatureModel.EndpointsOf)
            .Concat(type.GetMembers().OfType<IMethodSymbol>().SelectMany(m => m.GetAttributes()).Where(a => Signatures.IsMajal(a.AttributeClass, "OnAttribute") || Signatures.IsMajal(a.AttributeClass, "ReactsAttribute")));
        if (triggers.Count() > 1) context.Report(MajalDiagnostics.SeveralTriggers, type, type.Name);

        if (FeatureModel.Extract(type, new Diagnostics(), context.CancellationToken) is not { Endpoint: { } endpoint } model) return;
        var request = type.GetTypeMembers().First(t => FeatureModel.EndpointOf(t) is not null);

        var isGuarded = endpoint.Policies.Count + endpoint.ResourcePolicies.Count > 0;
        if (!isGuarded && !endpoint.IsPublic) context.Report(MajalDiagnostics.Unguarded, request, request.Name);
        foreach (var policy in endpoint.ResourcePolicies.Where(p => !model.Arguments.Any(a => a.Load is { IsOptional: false } load && load.Aggregate == p.Resource)))
            context.Report(MajalDiagnostics.PolicyWithoutResource, request, Source.ShortName(policy.Name), Source.ShortName(policy.Resource), type.Name);
        if (contents.OwnerOf(type) is { } module && contents.Endpoints[type.Name].Any(t => !SymbolEqualityComparer.Default.Equals(t, type) && contents.OwnerOf(t) == module))
            context.Report(MajalDiagnostics.SameFeatureName, type, module, type.Name);
        if (isGuarded && request.HasMajalAttribute("PublicAttribute")) context.Report(MajalDiagnostics.PublicAndGuarded, request, request.Name);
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
        var isEntity = type.HasMajalAttribute("EntityAttribute");
        var value = TypeFacts.PrimitiveOf(type);

        foreach (var name in method.GetAttributes().Where(a => a.AttributeClass?.ContainingNamespace?.ToDisplayString() == nameof(Majal)).Select(a => a.AttributeClass!.Name).Distinct())
        {
            var (belongs, where, fits, shape) = name switch
            {
                "FactoryAttribute" or "TransitionAttribute" => (isAggregate, "in an [Aggregate] or its states", true, ""),
                "InvariantAttribute" => (isAggregate || isEntity, "in an [Aggregate], its states or an [Entity]", Signatures.IsInvariant(method), "an instance method without parameters that returns 'Refused?'"),
                "RuleAttribute" => (value is not null, "in a value object", value is null || Signatures.IsRule(method, value), "a static method that takes the raw value and returns 'Refused?'"),
                "NormalizeAttribute" => (value is not null, "in a value object", value is null || Signatures.IsNormalizer(method, value), "a static method that takes the raw value and returns it cleaned"),
                // Without a request the event's method handles, and one marked [Handle] would never run.
                "HandleAttribute" => (isFeature && (RequestOf(type) is not null || !type.GetMembers().Any(m => m.HasMajalAttribute("OnAttribute") || m.HasMajalAttribute("ReactsAttribute"))), "in a [Feature] with an endpoint request", true, ""),
                "OnAttribute" or "ReactsAttribute" => (isFeature, "in a [Feature]", true, ""),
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
            if (!method.HasMajalAttribute("HandleAttribute") && !method.HasMajalAttribute("OnAttribute") && !method.HasMajalAttribute("ReactsAttribute"))
                context.Report(MajalDiagnostics.UselessAttribute, parameter, "Load", parameter.Name, "on a parameter of a [Handle], [On<TEvent>] or [Reacts<TEvent>] method");
        }
    }

    private static INamedTypeSymbol? RequestOf(INamedTypeSymbol feature) => feature.GetTypeMembers().FirstOrDefault(t => FeatureModel.EndpointOf(t) is not null);

    private static IMethodSymbol? HandlerOf(INamedTypeSymbol feature) => feature.GetMembers().OfType<IMethodSymbol>()
        .FirstOrDefault(m => m.HasMajalAttribute("HandleAttribute") || m.HasMajalAttribute("OnAttribute") || m.HasMajalAttribute("ReactsAttribute"));

    private static string NamespaceOf(INamedTypeSymbol type) => Source.NamespaceOf(type);

    /// <summary>What types have to be compared with: everything of a kind that the compilation has.</summary>
    /// <param name="Endpoints">The features with a request, by their name.</param>
    /// <param name="Adapters">The adapters of each port.</param>
    /// <param name="Owners">The properties that hold each entity.</param>
    /// <param name="Followed">The events that a feature follows.</param>
    private sealed record Contents(
        IReadOnlyList<INamedTypeSymbol> Modules, ILookup<string, INamedTypeSymbol> Routes, ILookup<string, INamedTypeSymbol> Endpoints,
        ILookup<ISymbol?, INamedTypeSymbol> Adapters, ILookup<ISymbol?, string> Owners, HashSet<ISymbol?> Followed)
    {
        /// <summary>The namespace of the module that a type is in.</summary>
        public string? OwnerOf(INamedTypeSymbol type) => ModuleNamespaces.OwnerOf(NamespaceOf(type), Modules.Select(NamespaceOf));

        public static IEnumerable<INamedTypeSymbol> PortsOf(INamedTypeSymbol type) => type.GetAttributes()
            .Where(a => Signatures.IsMajal(a.AttributeClass, "AdapterAttribute")).Select(a => a.AttributeClass!.TypeArguments[0]).OfType<INamedTypeSymbol>();

        private static IEnumerable<(ISymbol Entity, string Owner)> EntitiesOf(INamedTypeSymbol type) => type.GetMembers().OfType<IPropertySymbol>()
            .Where(p => Signatures.IsMajal(p.Type, "EntityList") || Signatures.IsMajal(p.Type, "AppendOnly"))
            .Select(p => ((ISymbol)((INamedTypeSymbol)p.Type).TypeArguments[0].WithNullableAnnotation(NullableAnnotation.NotAnnotated), $"{type.Name}.{p.Name}"));

        public static Contents Of(Compilation compilation)
        {
            var types = Source.AllTypes(compilation.Assembly.GlobalNamespace).ToList();
            var features = types.Where(t => t.HasMajalAttribute("FeatureAttribute")).ToList();
            var routes = features
                .Select(t => (Type: t, FeatureModel.Extract(t, new Diagnostics(), default)?.Endpoint))
                .Where(t => t.Endpoint is not null).ToList();
            var symbols = SymbolEqualityComparer.Default;
            // States of one aggregate can share a list: it is one property, stored once.
            var owners = types.Where(t => t.HasMajalAttribute("AggregateAttribute"))
                .SelectMany(t => t.GetTypeMembers().Where(s => s.HasMajalAttribute("StateAttribute")).Prepend(t).SelectMany(s => EntitiesOf(s).Select(e => (e.Entity, e.Owner, Column: t.Name + e.Owner.Substring(s.Name.Length))))
                    .GroupBy(e => e.Column).Select(g => (g.First().Entity, g.First().Owner)));
            return new Contents(
                [.. types.Where(t => t.HasMajalAttribute("ModuleAttribute"))],
                routes.ToLookup(t => KeyOf(t.Endpoint!), t => t.Type),
                routes.ToLookup(t => t.Type.Name, t => t.Type),
                types.SelectMany(t => PortsOf(t).Select(p => (Port: p, Type: t))).ToLookup(t => (ISymbol?)t.Port, t => t.Type, symbols),
                owners.ToLookup(o => (ISymbol?)o.Entity, o => o.Owner, symbols),
                new HashSet<ISymbol?>(features.SelectMany(f => f.GetMembers().OfType<IMethodSymbol>()).SelectMany(FeatureModel.EventTriggersOf).Select(a => a.TypeArguments[0]), symbols));
        }

        /// <summary>Two routes are the same when they differ only in the names of their parameters.</summary>
        public static string KeyOf(EndpointModel endpoint) =>
            endpoint.Method + " " + Parameter.Replace(endpoint.Route.Trim('/').ToLowerInvariant(), m => "{" + m.Groups[2].Value + "}");

        public static IEnumerable<string> ParametersOf(string route) => Parameter.Matches(route).Cast<Match>().Select(m => m.Groups[1].Value);

        private static readonly Regex Parameter = new(@"\{\*{0,2}(\w+)([^}]*)\}", RegexOptions.CultureInvariant);
    }
}
