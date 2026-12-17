using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Majal.Common.Abstractions;

/// <summary>
/// How a generator turns one attribute into one generated file per target. Every feature is the same pipeline:
/// <list type="number">
/// <item><b>Extract</b> (the only step that sees symbols) builds small equatable facts, or diagnostics.</item>
/// <item><b>Resolve</b> combines the facts with the feature's options slice into the model to emit.</item>
/// <item><b>Render</b> turns the model into source; it is a pure function and never sees Roslyn.</item>
/// </list>
/// Each target flows through on its own, so editing one type re-renders only that type.
/// </summary>
public sealed class Feature<TFacts, TOptions, TModel>
    where TFacts : struct where TModel : struct
{
    /// <summary>Metadata names of the attribute, e.g. <c>Majal.EntityAttribute</c> and <c>Majal.EntityAttribute`1</c>.</summary>
    public IReadOnlyList<string> Attributes { get; init; } = null!;

    /// <summary>The file name suffix: <c>{hint}.{Suffix}.g.cs</c>.</summary>
    public string Suffix { get; init; } = null!;

    /// <summary>Cheap syntactic check on the attributed node.</summary>
    public Func<SyntaxNode, CancellationToken, bool> Predicate { get; init; } = null!;

    public Func<GeneratorAttributeSyntaxContext, CancellationToken, Extracted<TFacts>> Extract { get; init; } = null!;

    /// <summary>Selects the options this feature reads, so unrelated option changes don't invalidate it.</summary>
    public Func<MajalOptions, TOptions> Options { get; init; } = null!;

    public Func<TFacts, TOptions, Extracted<TModel>> Resolve { get; init; } = null!;

    public Func<TModel, TypeShape> Shape { get; init; } = null!;

    public Func<TModel, string> Render { get; init; } = null!;
}

public static class FeaturePipeline
{
    /// <summary>Registers <paramref name="feature"/> and returns its models, for generators that also aggregate them.</summary>
    public static IncrementalValuesProvider<Extracted<TModel>>[] Register<TFacts, TOptions, TModel>(
        this IncrementalGeneratorInitializationContext context,
        Feature<TFacts, TOptions, TModel> feature)
        where TFacts : struct where TModel : struct
    {
        var options = MajalOptions.Provider(context)
            .Select((o, _) => feature.Options(o))
            .WithTrackingName(TrackingNames.Options);

        var results = new List<IncrementalValuesProvider<Extracted<TModel>>>();

        foreach (var attribute in feature.Attributes)
        {
            var models = context.SyntaxProvider
                .ForAttributeWithMetadataName(attribute, feature.Predicate, feature.Extract)
                .WithTrackingName(TrackingNames.Extract)
                .Combine(options)
                .Select((pair, _) => Resolve(feature, pair.Left, pair.Right))
                .WithTrackingName(TrackingNames.Resolve);

            context.RegisterSourceOutput(models, (spc, extracted) => Emit(spc, feature, extracted));
            results.Add(models);
        }

        return results.ToArray();
    }

    private static Extracted<TModel> Resolve<TFacts, TOptions, TModel>(
        Feature<TFacts, TOptions, TModel> feature, Extracted<TFacts> facts, TOptions options)
        where TFacts : struct where TModel : struct
    {
        if (facts.Model is not { } model) return new Extracted<TModel>(null, facts.Diagnostics);

        var resolved = feature.Resolve(model, options);
        return facts.Diagnostics.Count == 0
            ? resolved
            : new Extracted<TModel>(resolved.Model,
                new EquatableList<DiagnosticInfo>(facts.Diagnostics.Concat(resolved.Diagnostics)));
    }

    private static void Emit<TFacts, TOptions, TModel>(SourceProductionContext context,
        Feature<TFacts, TOptions, TModel> feature, Extracted<TModel> extracted)
        where TFacts : struct where TModel : struct
    {
        foreach (var diagnostic in extracted.Diagnostics) context.ReportDiagnostic(diagnostic.ToDiagnostic());
        if (extracted.Model is not { } model) return;

        AddSource(context, $"{feature.Shape(model).HintName}.{feature.Suffix}", feature.Render(model));
    }

    public static void AddSource(SourceProductionContext context, string hintNameWithoutExtension, string source) =>
        context.AddSource($"{hintNameWithoutExtension}.g.cs", SourceText.From(source, Encoding.UTF8));

    public static bool IsClass(SyntaxNode node, CancellationToken _) =>
        node is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax
            or Microsoft.CodeAnalysis.CSharp.Syntax.RecordDeclarationSyntax;

    public static bool IsClassOrStruct(SyntaxNode node, CancellationToken _) =>
        node is Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax
            and not Microsoft.CodeAnalysis.CSharp.Syntax.InterfaceDeclarationSyntax;
}
