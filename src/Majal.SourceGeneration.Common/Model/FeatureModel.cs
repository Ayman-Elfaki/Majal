using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majal.Common.Abstractions;

public sealed record EndpointModel(string Method, string Route, bool IsPublic, EquatableList<string> Policies, EquatableList<MemberFacts> Fields);

public enum ArgumentKind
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
public sealed record ArgumentModel(ArgumentKind Kind, string Name, string Type, LoadModel? Load);

public sealed record LoadModel(string Aggregate, string IdType, string Name, string? State, string IdMember, string? VersionMember);

public enum ResultKind
{
    Nothing,
    Value,
    Decision,
}

/// <summary>What a handler returns; for a decision, the state and its aggregate.</summary>
public sealed record ResultModel(ResultKind Kind, bool IsAsync, string? State = null, string? Aggregate = null, string? IdType = null);

/// <summary>A feature: one trigger, one handler.</summary>
public sealed record FeatureModel(
    TypeShape Shape, EquatableList<string> Usings, string InputType, EndpointModel? Endpoint, string Handler,
    EquatableList<ArgumentModel> Arguments, ResultModel Result, string? Validator, string? Responder)
{
    public bool Creates => Result.Kind == ResultKind.Decision && Arguments.All(a => a.Kind != ArgumentKind.Load);

    public static FeatureModel? Extract(INamedTypeSymbol symbol, Diagnostics diagnostics, CancellationToken ct)
    {
        var methods = symbol.GetMembers().OfType<IMethodSymbol>().Where(m => m.IsStatic).ToList();
        var request = symbol.GetTypeMembers().FirstOrDefault(t => EndpointOf(t) is not null);
        var handlers = methods.Where(m => m.HasMajalAttribute(request is null ? "OnAttribute" : "HandleAttribute")).ToList();
        if (handlers.Count != 1)
        {
            diagnostics.Add(MajalDiagnostics.NoHandler, symbol, symbol.Name);
            return null;
        }

        var handler = handlers[0];
        var input = request ?? (INamedTypeSymbol)handler.MajalAttribute("OnAttribute")!.AttributeClass!.TypeArguments[0];
        var arguments = handler.Parameters.Select(p => ArgumentOf(p, input, diagnostics, ct)).ToList();
        var endpoint = request is null ? null : ReadEndpoint(request, diagnostics);
        var usings = handler.DeclaringSyntaxReferences[0].SyntaxTree.GetRoot(ct).DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
            .OfType<UsingDirectiveSyntax>().Where(u => u.GlobalKeyword.IsKind(SyntaxKind.None)).Select(u => u.WithoutTrivia().NormalizeWhitespace().ToString());

        return new FeatureModel(TypeShape.From(symbol), new(usings), input.ToFullyQualifiedName(), endpoint, handler.Name, new(arguments),
            ResultOf(handler.ReturnType),
            methods.FirstOrDefault(m => m.HasMajalAttribute("ValidateAttribute") && Signatures.IsValidator(m, input))?.Name,
            methods.FirstOrDefault(m => m.HasMajalAttribute("RespondAttribute") && Signatures.IsResponder(m, handler))?.Name);
    }

    public static AttributeData? EndpointOf(INamedTypeSymbol type) => EndpointsOf(type).FirstOrDefault();

    public static IEnumerable<AttributeData> EndpointsOf(INamedTypeSymbol type) => type.GetAttributes()
        .Where(a => a.AttributeClass?.BaseType is { Name: "EndpointAttribute" } b && b.ContainingNamespace.ToDisplayString() == nameof(Majal));

    private static EndpointModel ReadEndpoint(INamedTypeSymbol request, Diagnostics diagnostics)
    {
        var attribute = EndpointOf(request)!;
        var policies = request.GetAttributes().Where(a => a.AttributeClass is { Name: "AuthorizeAttribute", TypeArguments.Length: 1 })
            .Select(a => a.AttributeClass!.TypeArguments[0].ToFullyQualifiedName()).ToList();
        // Policies win over [Public], so a contradiction never opens an endpoint.
        var isPublic = policies.Count == 0 && request.HasMajalAttribute("PublicAttribute");
        var fields = TypeFacts.MembersOf(request).ToList();
        foreach (var unreadable in Unreadable(request, []))
            diagnostics.Add(MajalDiagnostics.RequestShape, unreadable.DeclaringSyntaxReferences.Length > 0 ? unreadable : request, unreadable.Name);

        var name = attribute.AttributeClass!.Name;
        return new EndpointModel(name.Substring(0, name.Length - "Attribute".Length).ToUpperInvariant(),
            attribute.ConstructorArguments.FirstOrDefault().Value as string ?? "/", isPublic, new(policies), new(fields));
    }

    /// <summary>The records of a request with data that the generated reader would leave out, the nested ones included.</summary>
    private static IEnumerable<INamedTypeSymbol> Unreadable(ITypeSymbol type, List<ITypeSymbol> seen)
    {
        if (type is INamedTypeSymbol { TypeArguments.Length: 1 } wrapper
            && (wrapper.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T || Signatures.IsMajal(wrapper, "ValueList") || Signatures.IsMajal(wrapper, "NonEmptyList")))
            return Unreadable(wrapper.TypeArguments[0], seen);
        if (type is not INamedTypeSymbol record || TypeFacts.PrimitiveOf(record) is not null || seen.Contains(record, SymbolEqualityComparer.Default)) return [];
        if (!record.IsRecord) return seen.Count == 0 ? [record] : [];

        seen.Add(record);
        var parameters = TypeFacts.PrimaryConstructor(record)?.Parameters ?? [];
        var isWhole = record.IsReferenceType && record.GetMembers().OfType<IPropertySymbol>().Where(AggregateModel.IsStored)
            .All(p => parameters.Any(q => q.Name == p.Name));
        return (isWhole ? Enumerable.Empty<INamedTypeSymbol>() : [record]).Concat(parameters.SelectMany(p => Unreadable(p.Type, seen)));
    }

    private static ArgumentModel ArgumentOf(IParameterSymbol parameter, INamedTypeSymbol input, Diagnostics diagnostics, CancellationToken ct)
    {
        if (parameter.MajalAttribute("LoadAttribute") is { } load)
            return new ArgumentModel(ArgumentKind.Load, parameter.Name, parameter.Type.ToFullyQualifiedName(), LoadOf(parameter, load, input, diagnostics));
        if (SymbolEqualityComparer.Default.Equals(parameter.Type, input))
            return new ArgumentModel(ArgumentKind.Input, parameter.Name, parameter.Type.ToFullyQualifiedName(), null);
        if (parameter.Type.ToDisplayString() == "System.Threading.CancellationToken")
            return new ArgumentModel(ArgumentKind.Cancellation, parameter.Name, "", null);
        var written = (parameter.DeclaringSyntaxReferences[0].GetSyntax(ct) as ParameterSyntax)?.Type?.ToString();
        return new ArgumentModel(ArgumentKind.Service, parameter.Name, written ?? parameter.Type.ToFullyQualifiedName(), null);
    }

    private static LoadModel? LoadOf(IParameterSymbol parameter, AttributeData load, INamedTypeSymbol input, Diagnostics diagnostics)
    {
        if (AggregateOf(parameter.Type) is not { } aggregate || IdOf(aggregate) is not { } id)
        {
            diagnostics.Add(MajalDiagnostics.LoadType, parameter, parameter.Name);
            return null;
        }

        string? Named(string name) => load.NamedArguments.FirstOrDefault(a => a.Key == name).Value.Value as string;
        var named = Named("Id");
        var members = input.GetMembers().OfType<IPropertySymbol>().ToList();
        var matches = members.Where(p => SymbolEqualityComparer.Default.Equals(p.Type, id) && (named is null || p.Name == named)).ToList();
        if (matches.Count != 1)
        {
            diagnostics.Add(MajalDiagnostics.LoadId, parameter, input.Name, id.Name, parameter.Name);
            return null;
        }

        var version = Named("Version");
        if (version is not null && !members.Any(p => p.Name == version && p.Type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString() is "long" or "long?"))
        {
            diagnostics.Add(MajalDiagnostics.LoadVersion, parameter, input.Name, version);
            return null;
        }

        var isState = !SymbolEqualityComparer.Default.Equals(parameter.Type, aggregate);
        return new LoadModel(aggregate.ToFullyQualifiedName(), id.ToFullyQualifiedName(), Names.Snake(aggregate.Name),
            isState ? AggregateModel.StoredNameOf(parameter.Type) : null, matches[0].Name, version);
    }

    private static ResultModel ResultOf(ITypeSymbol type)
    {
        var isAsync = false;
        if (type is INamedTypeSymbol { Name: "Task" or "ValueTask" } task && task.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks")
        {
            if (task.TypeArguments.Length == 0) return new ResultModel(ResultKind.Nothing, true);
            (type, isAsync) = (task.TypeArguments[0], true);
        }

        if (type.SpecialType == SpecialType.System_Void) return new ResultModel(ResultKind.Nothing, false);
        return type is INamedTypeSymbol { Name: "Decision", TypeArguments.Length: 1 } decision
               && decision.ContainingNamespace.ToDisplayString() == nameof(Majal)
               && AggregateOf(decision.TypeArguments[0]) is { } aggregate && IdOf(aggregate) is { } id
            ? new ResultModel(ResultKind.Decision, isAsync, decision.TypeArguments[0].ToFullyQualifiedName(), aggregate.ToFullyQualifiedName(), id.ToFullyQualifiedName())
            : new ResultModel(ResultKind.Value, isAsync);
    }

    /// <summary>The aggregate that <paramref name="type"/> is, or is a state of.</summary>
    public static INamedTypeSymbol? AggregateOf(ITypeSymbol? type)
    {
        for (var current = type as INamedTypeSymbol; current is not null; current = current.BaseType)
        {
            if (current.HasMajalAttribute("AggregateAttribute")) return current;
        }

        return null;
    }

    private static ITypeSymbol? IdOf(INamedTypeSymbol aggregate) => aggregate.GetMembers("Id").OfType<IPropertySymbol>().FirstOrDefault()?.Type;
}
