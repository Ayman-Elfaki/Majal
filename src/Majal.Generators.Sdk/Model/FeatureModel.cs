using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majal.Generators.Sdk;

internal sealed record EndpointModel(string Method, string Route, bool IsPublic, EquatableList<string> Policies, EquatableList<MemberFacts> Fields, bool IsPaged, EquatableList<ResourcePolicyModel> ResourcePolicies);

/// <summary>The input record of a job, and when the job runs by itself.</summary>
/// <param name="Name">The record's name inside the feature.</param>
internal sealed record JobModel(string Name, string? Cron, string? TimeZone);

/// <summary>A policy that is asked about a loaded aggregate.</summary>
internal sealed record ResourcePolicyModel(string Name, string Resource);

internal enum TriggerKind
{
    Endpoint,

    /// <summary>An event, after the commit.</summary>
    On,

    /// <summary>An event, before the commit.</summary>
    Reacts,

    /// <summary>A request for work in the background, or a schedule.</summary>
    Job,
}

internal enum ArgumentKind
{
    Input,
    Load,
    Service,
    Cancellation,
}

/// <summary>An argument of a feature's method.</summary>
/// <param name="Type">
/// For a service, the type as it is written in the source: it may name a generated type, which generators cannot see.
/// </param>
internal sealed record ArgumentModel(ArgumentKind Kind, string Name, string Type, LoadModel? Load);

/// <param name="IdMember">The input's property with the id, unless a specification finds it.</param>
/// <param name="IsOptional">Whether the handler takes <see langword="null"/> for it.</param>
internal sealed record LoadModel(string Aggregate, string IdType, string Name, string? State, string? VersionMember, bool IsOptional, string? IdMember, SpecificationModel? Specification)
{
    /// <summary>Whether the handler does not run without one, so that a policy is asked for sure.</summary>
    public bool IsCertain => !IsOptional && Specification?.Limit is null;

    /// <summary>Whether it is refused when there is none. An optional one can still have an id that nothing has.</summary>
    public bool CanMiss => IsCertain || Specification is null;

    /// <summary>Whether it is refused for what is there: another state or version, or too many.</summary>
    public bool CanConflict => VersionMember is not null || Specification is { Limit: not null, IsBatch: false } || (State is not null && CanMiss);
}

/// <summary>What finds an aggregate that is not loaded by its id.</summary>
/// <param name="Value">The expression that makes the specification from the input.</param>
/// <param name="IsHidden">Whether the state that is asked for is a hidden one.</param>
/// <param name="Limit">How many a list may have; <see langword="null"/> for a single aggregate.</param>
/// <param name="IsBatch">Whether the handler can see that the limit left some out.</param>
internal sealed record SpecificationModel(string Value, string RowType, bool IsHidden, int? Limit, bool IsBatch);

internal enum ResultKind
{
    Nothing,
    Value,

    /// <summary>A refusal, or nothing when all is well.</summary>
    Refusal,

    /// <summary>An <c>Answer&lt;T&gt;</c>, which holds a value or a refusal.</summary>
    Answer,
    Decision,
}

/// <summary>What a handler returns; for a decision, the state and its aggregate.</summary>
internal sealed record ResultModel(ResultKind Kind, bool IsAsync, string? State = null, string? Aggregate = null, string? IdType = null, bool IsOptional = false, string? ValueType = null);

/// <summary>A feature: one trigger, one handler.</summary>
/// <param name="Starts">Whether it calls a factory of an aggregate that it loads.</param>
/// <param name="Finds">Whether a service can hand it an aggregate of the kind it answers with.</param>
internal sealed record FeatureModel(
    TypeShape Shape, TriggerKind Trigger, EquatableList<string> Usings, string InputType, EndpointModel? Endpoint, JobModel? Job,
    EquatableList<ArgumentModel> Arguments, ResultModel Result, string? Validator, string? Responder, string? ResponderType, bool Starts, bool Finds)
{
    /// <summary>
    /// Whether what it answers can be a new aggregate, for documentation. At run time the aggregate itself says whether it is
    /// new. One that is loaded for sure is what a feature is about, unless the handler calls a factory all the same.
    /// </summary>
    public bool MayCreate => Result.Kind == ResultKind.Decision && (Starts || !LoadsOfResult.Any(l => l.IsCertain));

    /// <summary>Whether it can be nothing else.</summary>
    public bool OnlyCreates => MayCreate && !Result.IsOptional && !LoadsOfResult.Any() && !Finds;

    private IEnumerable<LoadModel> LoadsOfResult => Arguments.Select(a => a.Load).OfType<LoadModel>().Where(l => l.Aggregate == Result.Aggregate);

    /// <summary>The attributes that say when a feature runs. They are what makes a class one, and there has to be exactly one.</summary>
    public static IEnumerable<AttributeData> TriggersOf(INamedTypeSymbol type) => type.GetAttributes().Where(a => KindOf(a) is not null);

    public static bool IsFeature(INamedTypeSymbol type) => TriggersOf(type).Any();

    private static TriggerKind? KindOf(AttributeData attribute) => attribute.AttributeClass switch
    {
        { BaseType: { } verb } when Signatures.IsMajal(verb, "EndpointAttribute") => TriggerKind.Endpoint,
        var type when Signatures.IsMajal(type, "JobAttribute") => TriggerKind.Job,
        var type when Signatures.IsMajal(type, "OnAttribute") => TriggerKind.On,
        var type when Signatures.IsMajal(type, "ReactsAttribute") => TriggerKind.Reacts,
        _ => null,
    };

    /// <summary>The record or the event that starts a feature.</summary>
    public static INamedTypeSymbol? InputOf(INamedTypeSymbol type) => TriggersOf(type).FirstOrDefault() is not { } trigger ? null : KindOf(trigger) switch
    {
        TriggerKind.Endpoint => type.GetTypeMembers("Request").FirstOrDefault(),
        TriggerKind.Job => type.GetTypeMembers("Input").FirstOrDefault(),
        _ => trigger.AttributeClass!.TypeArguments[0] as INamedTypeSymbol,
    };

    /// <summary>The method that does the work of a feature, found by its name.</summary>
    public static bool IsHandler(IMethodSymbol method) => method is { Name: "Handle", IsStatic: true, MethodKind: MethodKind.Ordinary };

    /// <summary>What is wrong with a trigger on something that can be no feature.</summary>
    public static string? ProblemOfPlace(INamedTypeSymbol type) => IsFeature(type) && !type.IsStatic
        ? $"[{NameOf(TriggersOf(type).First())}] goes on the 'static partial class' of the feature" : null;

    /// <summary>The name of an attribute as it is written.</summary>
    public static string NameOf(AttributeData attribute) => attribute.AttributeClass!.Name.Replace("Attribute", "");

    public static FeatureModel? Extract(INamedTypeSymbol symbol, Diagnostics diagnostics, CancellationToken ct)
    {
        var triggers = TriggersOf(symbol).ToList();
        if (triggers.Count != 1 || triggers[0].AttributeClass is { TypeArguments.Length: > 1 } && KindOf(triggers[0]) != TriggerKind.Endpoint)
        {
            diagnostics.Add(MajalDiagnostics.SeveralTriggers, symbol, symbol.Name);
            return null;
        }

        var (attribute, trigger) = (triggers[0], KindOf(triggers[0])!.Value);
        if (InputOf(symbol) is not { } input)
        {
            if (trigger is TriggerKind.Endpoint or TriggerKind.Job)
                diagnostics.Add(MajalDiagnostics.FeatureShape, symbol, symbol.Name, trigger == TriggerKind.Job ? "it needs a 'partial record' named 'Input' that says what the job is given" : "it needs a record named 'Request' that says what is sent");
            return null;
        }

        var methods = symbol.GetMembers().OfType<IMethodSymbol>().Where(m => m.IsStatic).ToList();
        var job = trigger == TriggerKind.Job ? ReadJob(input, attribute) : null;
        if (job is not null)
        {
            if (PartialDeclarations.FindNonPartial(input, ct) is { } type) diagnostics.Add(MajalDiagnostics.NotPartial, type, type.Name);
            if (!input.IsRecord || input.IsValueType || input.TypeParameters.Length > 0) diagnostics.Add(MajalDiagnostics.JobShape, input, input.Name);
            if (job.Cron is not null && TypeFacts.MembersOf(input).FirstOrDefault(m => m.Default is null) is { } member)
                diagnostics.Add(MajalDiagnostics.BadSchedule, input, symbol.Name, $"nobody is there to give it '{member.Name}'; remove that, or give it a default value");
            if (diagnostics.HasErrors) return null;
        }

        var handlers = methods.Where(IsHandler).ToList();
        if (handlers.Count != 1)
        {
            diagnostics.Add(MajalDiagnostics.NoHandler, symbol, symbol.Name);
            return null;
        }

        var handler = handlers[0];
        // It would be looked for among the services, and never be there.
        if (handler.Parameters.FirstOrDefault(p => p.Type.AllInterfaces.Concat([p.Type]).Any(t => Signatures.IsMajal(t, "IDomainEvent")) && !SymbolEqualityComparer.Default.Equals(p.Type, input)) is { } stranger)
        {
            diagnostics.Add(MajalDiagnostics.FeatureShape, stranger, symbol.Name, $"its handler takes '{stranger.Type.Name}', but what starts it is '{input.Name}'");
            return null;
        }

        var arguments = handler.Parameters.Select(p => ArgumentOf(p, input, diagnostics, ct)).ToList();
        var endpoint = trigger == TriggerKind.Endpoint ? ReadEndpoint(input, attribute, diagnostics) : null;
        var usings = handler.DeclaringSyntaxReferences[0].SyntaxTree.GetRoot(ct).DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
            .OfType<UsingDirectiveSyntax>().Where(u => u.GlobalKeyword.IsKind(SyntaxKind.None)).Select(u => u.WithoutTrivia().NormalizeWhitespace().ToString()).Distinct();

        var responder = methods.FirstOrDefault(m => m.HasMajalAttribute("RespondAttribute") && Signatures.IsResponder(m, handler));
        return new FeatureModel(TypeShape.From(symbol), trigger, new(usings), input.ToFullyQualifiedName(), endpoint, job, new(arguments),
            ResultOf(handler.ReturnType),
            methods.FirstOrDefault(m => m.HasMajalAttribute("ValidateAttribute") && Signatures.IsValidator(m, input))?.Name,
            responder?.Name, responder is null ? null : NameOf(responder.ReturnType), CallsFactoryOfLoaded(symbol, handler, ct), HandsOverResult(handler));
    }

    /// <summary>Whether the feature makes a new aggregate of a kind that it loads, going by the names in its source.</summary>
    private static bool CallsFactoryOfLoaded(INamedTypeSymbol feature, IMethodSymbol handler, CancellationToken ct)
    {
        var factories = handler.Parameters.Where(IsLoaded).Select(p => AggregateOf(LoadedOf(p))).OfType<INamedTypeSymbol>()
            .SelectMany(a => a.GetMembers().OfType<IMethodSymbol>().Where(m => m.HasMajalAttribute("FactoryAttribute")).Select(m => (Aggregate: a.Name, m.Name))).ToList();
        return factories.Count > 0 && feature.DeclaringSyntaxReferences.SelectMany(r => r.GetSyntax(ct).DescendantNodes()).OfType<MemberAccessExpressionSyntax>()
            .Any(call => factories.Contains((call.Expression is MemberAccessExpressionSyntax inner ? inner.Name.Identifier.Text : call.Expression.ToString(), call.Name.Identifier.Text)));
    }

    /// <summary>Whether a service it takes, a repository above all, has a method that returns an aggregate like the one it answers with.</summary>
    private static bool HandsOverResult(IMethodSymbol handler)
    {
        return AggregatesIn(handler.ReturnType).FirstOrDefault() is { } result && handler.Parameters
            .Where(p => !IsLoaded(p))
            .SelectMany(p => p.Type.AllInterfaces.Prepend(p.Type))
            // What a repository finds comes from extension methods, which are no members of it.
            .SelectMany(t => Signatures.IsMajal(t, "IRepository") ? [t] : t.GetMembers().OfType<IMethodSymbol>().Select(m => m.ReturnType))
            .Any(t => AggregatesIn(t).Contains(result, SymbolEqualityComparer.Default));

        static IEnumerable<INamedTypeSymbol> AggregatesIn(ITypeSymbol type) => type is not INamedTypeSymbol named ? []
            : named.TypeArguments.Length > 0 ? named.TypeArguments.SelectMany(AggregatesIn)
            : AggregateOf(named) is { } aggregate ? [aggregate] : [];
    }

    /// <summary>The events in the <c>[On]</c> and <c>[Reacts]</c> of a feature or of a workflow's step, each with its attribute.</summary>
    public static IEnumerable<(AttributeData Attribute, INamedTypeSymbol Type)> EventsOf(ISymbol symbol) => symbol.TypesInMajal("OnAttribute").Concat(symbol.TypesInMajal("ReactsAttribute"));

    /// <summary>The name for a <c>typeof</c>, unless it is a type that is still to be generated.</summary>
    private static string? NameOf(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable) type = nullable.TypeArguments[0];
        return IsUnknown(type) || type is IErrorTypeSymbol ? null : type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToFullyQualifiedName();

        static bool IsUnknown(ITypeSymbol type) => type.TypeKind is TypeKind.Error or TypeKind.TypeParameter
            || type is IArrayTypeSymbol array && IsUnknown(array.ElementType)
            || type is INamedTypeSymbol named && named.TypeArguments.Any(IsUnknown);
    }

    private static JobModel ReadJob(INamedTypeSymbol input, AttributeData attribute)
    {
        string? Named(string name) => attribute.NamedArguments.FirstOrDefault(a => a.Key == name).Value.Value as string;
        return new JobModel(input.Name, Named("Cron"), Named("TimeZone"));
    }

    private static EndpointModel ReadEndpoint(INamedTypeSymbol request, AttributeData attribute, Diagnostics diagnostics)
    {
        // A policy of the application may be called Anyone too, and is asked like any other.
        var named = attribute.AttributeClass!.TypeArguments;
        var rules = named.Where(rule => !Signatures.IsMajal(rule, "Anyone")).ToList();
        var isPublic = rules.Count == 0 && named.Length == 1;
        // A rule of neither kind stays among the policies, where it does not compile.
        var resources = rules.SelectMany(rule => ResourcesOf(rule).Select(r => new ResourcePolicyModel(rule.ToFullyQualifiedName(), r.ToFullyQualifiedName()))).ToList();
        var policies = rules.Where(r => !ResourcesOf(r).Any() || r.AllInterfaces.Any(i => Signatures.IsMajal(i, "IPolicy") && !i.IsGenericType))
            .Select(r => r.ToFullyQualifiedName()).ToList();
        var isPaged = IsPaged(request);
        var fields = TypeFacts.MembersOf(request).Concat(isPaged ? TypeFacts.MembersOf(request.BaseType!) : []).ToList();
        foreach (var unreadable in Unreadable(request, []))
            diagnostics.Add(MajalDiagnostics.RequestShape, unreadable.DeclaringSyntaxReferences.Length > 0 ? unreadable : request, unreadable.Name);

        return new EndpointModel(NameOf(attribute).ToUpperInvariant(),
            attribute.ConstructorArguments.FirstOrDefault().Value as string ?? "/", isPublic, new(policies), new(fields), isPaged, new(resources));
    }

    /// <summary>What a policy has to be asked about.</summary>
    public static IEnumerable<ITypeSymbol> ResourcesOf(ITypeSymbol policy) =>
        policy.AllInterfaces.Where(i => i.IsGenericType && Signatures.IsMajal(i, "IPolicy")).Select(i => i.TypeArguments[0]);

    /// <summary>Whether a request takes the fields of a page too, by deriving from it.</summary>
    private static bool IsPaged(INamedTypeSymbol request) => Signatures.IsMajal(request.BaseType, "PageRequest");

    /// <summary>The records of a request with data that the generated reader would leave out, the nested ones included.</summary>
    private static IEnumerable<INamedTypeSymbol> Unreadable(ITypeSymbol type, List<ITypeSymbol> seen)
    {
        if (type is INamedTypeSymbol { TypeArguments.Length: 1 } wrapper
            && (wrapper.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T || Signatures.IsMajal(wrapper, "ValueList") || Signatures.IsMajal(wrapper, "NonEmptyList") || Signatures.IsMajal(wrapper, "EntityList")))
            return Unreadable(wrapper.TypeArguments[0], seen);
        if (type is not INamedTypeSymbol record || TypeFacts.PrimitiveOf(record) is not null || seen.Contains(record, SymbolEqualityComparer.Default)) return [];
        if (!record.IsRecord) return seen.Count == 0 ? [record] : [];

        // Only the request itself can ask for a page.
        var page = seen.Count == 0 && IsPaged(record) ? record.BaseType : null;
        seen.Add(record);
        var constructor = TypeFacts.PrimaryConstructor(record);
        var parameters = constructor?.Parameters ?? [];
        var isWhole = record.IsReferenceType
            && (constructor is not null || record.InstanceConstructors.Any(c => c.Parameters.Length == 0 && c.DeclaredAccessibility == Accessibility.Public))
            && TypeFacts.StoredOf(record).All(p => SymbolEqualityComparer.Default.Equals(p.ContainingType, page) || parameters.Any(q => q.Name == p.Name));
        return (isWhole ? Enumerable.Empty<INamedTypeSymbol>() : [record]).Concat(parameters.SelectMany(p => Unreadable(p.Type, seen)));
    }

    private static ArgumentModel ArgumentOf(IParameterSymbol parameter, INamedTypeSymbol input, Diagnostics diagnostics, CancellationToken ct)
    {
        if (IsLoaded(parameter))
            return new ArgumentModel(ArgumentKind.Load, parameter.Name, LoadedOf(parameter).ToFullyQualifiedName(), LoadOf(parameter, input, diagnostics));
        if (SymbolEqualityComparer.Default.Equals(parameter.Type, input))
            return new ArgumentModel(ArgumentKind.Input, parameter.Name, parameter.Type.ToFullyQualifiedName(), null);
        if (parameter.Type.ToDisplayString() == "System.Threading.CancellationToken")
            return new ArgumentModel(ArgumentKind.Cancellation, parameter.Name, "", null);
        var written = (parameter.DeclaringSyntaxReferences[0].GetSyntax(ct) as ParameterSyntax)?.Type?.ToString();
        return new ArgumentModel(ArgumentKind.Service, parameter.Name, written ?? parameter.Type.ToFullyQualifiedName(), null);
    }

    /// <summary>
    /// Whether a handler gets this parameter by loading it. An aggregate can come from nowhere else, nor can several, which need a
    /// specification: the container would have none, or give an empty list.
    /// </summary>
    private static bool IsLoaded(IParameterSymbol parameter) => parameter.HasMajalAttribute("LoadAttribute") || AggregateOf(parameter.Type) is not null
        || parameter.Type.AllInterfaces.Concat([parameter.Type]).OfType<INamedTypeSymbol>()
            .Any(i => i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T && AggregateOf(i.TypeArguments[0]) is not null);

    private static bool IsBySpecification(AttributeData? load) => load?.AttributeClass is { IsGenericType: true };

    private static bool IsList(IParameterSymbol parameter) =>
        IsBySpecification(parameter.MajalAttribute("LoadAttribute")) && (parameter.Type.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IReadOnlyList_T || Signatures.IsMajal(parameter.Type, "Batch"));

    /// <summary>The aggregate or state that is loaded, also when it is a list of them.</summary>
    private static ITypeSymbol LoadedOf(IParameterSymbol parameter) =>
        IsList(parameter) ? ((INamedTypeSymbol)parameter.Type).TypeArguments[0] : parameter.Type;

    private static LoadModel? LoadOf(IParameterSymbol parameter, INamedTypeSymbol input, Diagnostics diagnostics)
    {
        var load = parameter.MajalAttribute("LoadAttribute");
        if (parameter.GetAttributes().Count(a => Signatures.IsMajal(a.AttributeClass, "LoadAttribute")) > 1)
        {
            diagnostics.Add(MajalDiagnostics.UselessAttribute, parameter, "Load", parameter.Name, "once on a parameter");
            return null;
        }

        var loaded = LoadedOf(parameter);
        if (AggregateOf(loaded) is not { } aggregate || IdOf(aggregate) is not { } id)
        {
            diagnostics.Add(MajalDiagnostics.LoadType, parameter, parameter.Name);
            return null;
        }

        string? Named(string name) => load?.NamedArguments.FirstOrDefault(a => a.Key == name).Value.Value as string;
        var members = TypeFacts.StoredOf(input).ToList();
        var version = Named("Version");
        if (version is not null && !members.Any(p => p.Name == version && p.Type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString() is "long" or "long?"))
        {
            diagnostics.Add(MajalDiagnostics.LoadVersion, parameter, input.Name, version);
            return null;
        }

        var isOptional = parameter.Type.NullableAnnotation == NullableAnnotation.Annotated;
        var state = SymbolEqualityComparer.Default.Equals(loaded, aggregate) ? null : AggregateModel.StoredNameOf(loaded);
        LoadModel Model(bool isOptional, string? idMember, SpecificationModel? specification) =>
            new(aggregate.ToFullyQualifiedName(), id.ToFullyQualifiedName(), Names.Snake(aggregate.Name), state, version, isOptional, idMember, specification);

        if (IsBySpecification(load))
        {
            var limit = load!.NamedArguments.FirstOrDefault(a => a.Key == "Limit").Value.Value as int?;
            var isList = IsList(parameter);
            var problem = isList switch
            {
                true when limit is null or < 1 => "a list needs a Limit of 1 or more, or it could be the whole table",
                true when version is not null => "a Version is that of one aggregate, not of a list",
                false when limit is not null => "a Limit is for an IReadOnlyList or a Batch",
                _ => null,
            };
            if (problem is not null)
            {
                diagnostics.Add(MajalDiagnostics.ListShape, parameter, parameter.Name, problem);
                return null;
            }

            return SpecificationOf(parameter, load, aggregate, members, diagnostics) is { } value
                ? Model(isOptional, null, new SpecificationModel(value, AggregateModel.FullRowNameOf(TypeShape.From(aggregate)), state is not null && AggregateModel.IsHidden(loaded), limit, Signatures.IsMajal(parameter.Type, "Batch")))
                : null;
        }

        var named = Named("Id");
        var matches = members.Where(p => SymbolEqualityComparer.Default.Equals(isOptional ? Underlying(p.Type) : p.Type, id) && (named is null || p.Name == named)).ToList();
        if (matches.Count != 1)
        {
            diagnostics.Add(MajalDiagnostics.LoadId, parameter, input.Name, id.Name, parameter.Name);
            return null;
        }

        return Model(isOptional && !SymbolEqualityComparer.Default.Equals(matches[0].Type, id), matches[0].Name, null);
    }

    /// <summary>What a specification may take besides the input's data.</summary>
    private static readonly string[] Surroundings = ["Majal.ICaller", "System.Security.Claims.ClaimsPrincipal", "System.TimeProvider"];

    /// <summary>The call of the specification's constructor.</summary>
    private static string? SpecificationOf(IParameterSymbol parameter, AttributeData load, INamedTypeSymbol aggregate, List<IPropertySymbol> members, Diagnostics diagnostics)
    {
        var specification = load.AttributeClass!.TypeArguments[0];
        string? Fail(string problem)
        {
            diagnostics.Add(MajalDiagnostics.SpecificationShape, parameter, specification.Name, parameter.Name, problem);
            return null;
        }

        // The row may still have to be generated, so only its name can be compared.
        var row = AggregateModel.FullRowNameOf(TypeShape.From(aggregate));
        if (!specification.AllInterfaces.Any(i => i.IsGenericType && Signatures.IsMajal(i, "ISpecification")
                && i.TypeArguments[0] is var about && (about.TypeKind == TypeKind.Error ? about.Name == aggregate.Name + "Row" : about.ToFullyQualifiedName() == row))) return Fail($"it is no ISpecification<{aggregate.Name}Row>");
        if (specification is not INamedTypeSymbol { IsRecord: true, IsAbstract: false } type) return Fail("it has to be a record that is not abstract");
        var constructor = TypeFacts.PrimaryConstructor(type) ?? type.InstanceConstructors.FirstOrDefault(c => c is { Parameters.Length: 0, DeclaredAccessibility: Accessibility.Public });
        if (constructor is null) return Fail("it has to be a positional record");

        var arguments = new List<string>();
        foreach (var value in constructor.Parameters)
        {
            var valueType = value.Type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString();
            if (Surroundings.Contains(valueType)) arguments.Add($"{Names.Member(value.Name)}: context.Service<{value.Type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToFullyQualifiedName()}>()");
            else if (members.FirstOrDefault(m => m.Name == value.Name) is { } member)
            {
                // Also when it has a default: the value that is there was surely meant.
                if (!SymbolEqualityComparer.Default.Equals(Underlying(member.Type), Underlying(value.Type))) return Fail($"its '{value.Name}' is a {Text(value.Type)}, but that of the input is a {Text(member.Type)}");
                if (IsNullable(member.Type) && !IsNullable(value.Type)) return Fail($"its '{value.Name}' cannot be null, but that of the input can");
                arguments.Add($"{Names.Member(value.Name)}: input.{Names.Member(member.Name)}");
            }
            else if (!value.HasExplicitDefaultValue) return Fail($"the input has no '{value.Name}' for it");
        }

        return $"new {type.ToFullyQualifiedName()}({string.Join(", ", arguments)})";

        static string Text(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
        static bool IsNullable(ITypeSymbol type) => type.NullableAnnotation == NullableAnnotation.Annotated || !SymbolEqualityComparer.Default.Equals(type, Underlying(type));
    }

    private static ITypeSymbol Underlying(ITypeSymbol type) =>
        type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable ? nullable.TypeArguments[0] : type;

    private static ResultModel ResultOf(ITypeSymbol type)
    {
        var isAsync = false;
        if (type is INamedTypeSymbol { Name: "Task" or "ValueTask" } task && task.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks")
        {
            if (task.TypeArguments.Length == 0) return new ResultModel(ResultKind.Nothing, true);
            (type, isAsync) = (task.TypeArguments[0], true);
        }

        if (type.SpecialType == SpecialType.System_Void) return new ResultModel(ResultKind.Nothing, false);
        if (Signatures.IsMajal(type, "Refused")) return new ResultModel(ResultKind.Refusal, isAsync);
        if (type is INamedTypeSymbol { TypeArguments: { Length: 1 } answer } && Signatures.IsMajal(type, "Answer")) return new ResultModel(ResultKind.Answer, isAsync, ValueType: NameOf(answer[0]));
        // Nothing was decided when an optional decision is null.
        var isOptional = !SymbolEqualityComparer.Default.Equals(type, Underlying(type));
        return Underlying(type) is INamedTypeSymbol { Name: "Decision", TypeArguments.Length: 1 } decision
               && decision.ContainingNamespace.ToDisplayString() == nameof(Majal)
               && AggregateOf(decision.TypeArguments[0]) is { } aggregate && IdOf(aggregate) is { } id
            ? new ResultModel(ResultKind.Decision, isAsync, decision.TypeArguments[0].ToFullyQualifiedName(), aggregate.ToFullyQualifiedName(), id.ToFullyQualifiedName(), isOptional)
            : new ResultModel(ResultKind.Value, isAsync, ValueType: NameOf(type));
    }

    /// <summary>The aggregate that <paramref name="type"/> is, or is a state of.</summary>
    public static INamedTypeSymbol? AggregateOf(ITypeSymbol? type)
    {
        for (var current = type as INamedTypeSymbol; current is not null; current = current.BaseType)
        {
            if (AggregateModel.IsAggregate(current)) return (INamedTypeSymbol)current.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
        }

        return null;
    }

    private static ITypeSymbol? IdOf(INamedTypeSymbol aggregate) => aggregate.GetMembers("Id").OfType<IPropertySymbol>().FirstOrDefault()?.Type;
}
