using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majal.Generators.Sdk;

/// <summary>What was read from one attributed type: a model to emit, diagnostics to report, or both.</summary>
public sealed record Extracted<TModel>(TModel? Model, EquatableList<DiagnosticInfo> Diagnostics)
    where TModel : class;

/// <summary>
/// Every generator is the same pipeline: <b>extract</b> reads the symbols of one target into a small equatable model (the
/// only step that sees Roslyn), and <b>render</b> turns the model into source. Each target flows through on its own, so
/// editing one type renders only that type again.
/// </summary>
public static class Targets
{
    /// <summary>
    /// The attributes that make a class a feature. There are several, so read them together with the overload that takes a list:
    /// it reads each class once, whatever is on it.
    /// </summary>
    /// <remarks>Those with several events are not here: they are for the steps of a workflow, and an analyzer says so.</remarks>
    public static IReadOnlyList<string> FeatureAttributes { get; } =
    [
        .. new[] { "Get", "Post", "Put", "Delete" }.SelectMany(verb => new[] { 1, 2, 3 }.Select(policies => $"Majal.{verb}Attribute`{policies}")),
        "Majal.JobAttribute", "Majal.OnAttribute`1", "Majal.ReactsAttribute`1",
    ];

    public static IncrementalValuesProvider<Extracted<TModel>> Read<TModel>(this IncrementalGeneratorInitializationContext context,
        string attribute, Func<INamedTypeSymbol, Diagnostics, CancellationToken, TModel?> extract)
        where TModel : class =>
        context.SyntaxProvider
            .ForAttributeWithMetadataName(attribute, static (node, _) => node is TypeDeclarationSyntax, (target, ct) => ReadTarget((INamedTypeSymbol)target.TargetSymbol, extract, ct))
            .WithTrackingName(TrackingNames.Extract);

    /// <summary>Reads the types that have any of these attributes. One that has several is read where the first of them stands.</summary>
    public static IReadOnlyList<IncrementalValuesProvider<Extracted<TModel>>> Read<TModel>(this IncrementalGeneratorInitializationContext context,
        IReadOnlyList<string> attributes, Func<INamedTypeSymbol, Diagnostics, CancellationToken, TModel?> extract)
        where TModel : class
    {
        var names = new HashSet<string>(attributes);
        return [.. attributes.Select(attribute => context.SyntaxProvider
            .ForAttributeWithMetadataName(attribute, static (node, _) => node is TypeDeclarationSyntax, (target, ct) =>
            {
                var symbol = (INamedTypeSymbol)target.TargetSymbol;
                var first = symbol.GetAttributes().First(a => names.Contains(MetadataNameOf(a.AttributeClass)));
                var isHere = MetadataNameOf(first.AttributeClass) == attribute && first.ApplicationSyntaxReference is { } written
                    && written.SyntaxTree == target.TargetNode.SyntaxTree && target.TargetNode.Span.Contains(written.Span);
                if (!isHere) return null;
                // One in the wrong place needs more than 'partial', so that is said first.
                if (FeatureModel.ProblemOfPlace(symbol) is not { } problem) return ReadTarget(symbol, extract, ct);
                var misplaced = new Diagnostics();
                misplaced.Add(MajalDiagnostics.FeatureShape, symbol, symbol.Name, problem);
                return new Extracted<TModel>(null, misplaced.ToList());
            })
            .Where(target => target is not null).Select((target, _) => target!)
            .WithTrackingName(TrackingNames.Extract))];

        static string MetadataNameOf(INamedTypeSymbol? type) => type is null ? "" : $"{type.ContainingNamespace?.ToDisplayString()}.{type.MetadataName}";
    }

    private static Extracted<TModel> ReadTarget<TModel>(INamedTypeSymbol symbol, Func<INamedTypeSymbol, Diagnostics, CancellationToken, TModel?> extract, CancellationToken ct)
        where TModel : class
    {
        var diagnostics = new Diagnostics();
        if (PartialDeclarations.FindNonPartial(symbol, ct) is { } type)
        {
            diagnostics.Add(MajalDiagnostics.NotPartial, type, type.Name);
            return new Extracted<TModel>(null, diagnostics.ToList());
        }

        var model = extract(symbol, diagnostics, ct);
        return new Extracted<TModel>(diagnostics.HasErrors ? null : model, diagnostics.ToList());
    }

    public static void Emit<TModel>(this IncrementalGeneratorInitializationContext context,
        IncrementalValuesProvider<Extracted<TModel>> targets, Func<TModel, string> hintName, Func<TModel, string> render)
        where TModel : class =>
        context.RegisterSourceOutput(targets, (output, target) =>
        {
            foreach (var diagnostic in target.Diagnostics) output.ReportDiagnostic(diagnostic.ToDiagnostic());
            if (target.Model is { } model) output.AddSource($"{hintName(model)}.g.cs", SourceText.From(render(model), Encoding.UTF8));
        });

    public static void Emit<TModel>(this IncrementalGeneratorInitializationContext context,
        IReadOnlyList<IncrementalValuesProvider<Extracted<TModel>>> targets, Func<TModel, string> hintName, Func<TModel, string> render)
        where TModel : class
    {
        foreach (var some in targets) context.Emit(some, hintName, render);
    }
}

/// <summary>Collects what keeps one target from being generated, while it is read.</summary>
public sealed class Diagnostics
{
    private readonly List<DiagnosticInfo> _items = [];

    public bool HasErrors => _items.Count > 0;

    public void Add(DiagnosticDescriptor descriptor, ISymbol symbol, params string[] arguments) =>
        _items.Add(DiagnosticInfo.Create(descriptor, symbol, arguments));

    public EquatableList<DiagnosticInfo> ToList() => new(_items);
}
