using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majal.Common.Abstractions;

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
    public static IncrementalValuesProvider<Extracted<TModel>> Read<TModel>(this IncrementalGeneratorInitializationContext context,
        string attribute, Func<INamedTypeSymbol, Diagnostics, CancellationToken, TModel?> extract)
        where TModel : class =>
        context.SyntaxProvider
            .ForAttributeWithMetadataName(attribute, static (node, _) => node is TypeDeclarationSyntax, (target, ct) =>
            {
                var symbol = (INamedTypeSymbol)target.TargetSymbol;
                var diagnostics = new Diagnostics();
                if (PartialDeclarations.FindNonPartial(symbol, ct) is { } type)
                {
                    diagnostics.Add(MajalDiagnostics.NotPartial, type, type.Name);
                    return new Extracted<TModel>(null, diagnostics.ToList());
                }

                var model = extract(symbol, diagnostics, ct);
                return new Extracted<TModel>(diagnostics.HasErrors ? null : model, diagnostics.ToList());
            })
            .WithTrackingName(TrackingNames.Extract);

    public static void Emit<TModel>(this IncrementalGeneratorInitializationContext context,
        IncrementalValuesProvider<Extracted<TModel>> targets, Func<TModel, string> hintName, Func<TModel, string> render)
        where TModel : class =>
        context.RegisterSourceOutput(targets, (output, target) =>
        {
            foreach (var diagnostic in target.Diagnostics) output.ReportDiagnostic(diagnostic.ToDiagnostic());
            if (target.Model is { } model) output.AddSource($"{hintName(model)}.g.cs", SourceText.From(render(model), Encoding.UTF8));
        });
}

/// <summary>Collects the diagnostics of one target while it is read.</summary>
public sealed class Diagnostics
{
    private readonly List<DiagnosticInfo> _items = [];

    /// <summary>Whether something is wrong that no code can be generated for.</summary>
    public bool HasErrors { get; private set; }

    public void Add(DiagnosticDescriptor descriptor, ISymbol symbol, params string[] arguments)
    {
        Report(descriptor, symbol, arguments);
        HasErrors = true;
    }

    /// <summary>
    /// Reports a mistake that the generated code does not depend on. The code is still generated, so the mistake is not
    /// buried under errors about missing members.
    /// </summary>
    public void Report(DiagnosticDescriptor descriptor, ISymbol symbol, params string[] arguments) =>
        _items.Add(DiagnosticInfo.Create(descriptor, symbol, arguments));

    public EquatableList<DiagnosticInfo> ToList() => new(_items);
}
