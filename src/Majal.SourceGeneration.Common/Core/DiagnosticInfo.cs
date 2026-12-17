using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Majal.Common.Abstractions;

/// <summary>
/// A location that is safe to keep in a pipeline model: unlike <see cref="Location"/> it holds no syntax tree, so it
/// doesn't keep old compilations alive or defeat the generator's caching.
/// </summary>
public readonly record struct LocationInfo(string FilePath, TextSpan Span, LinePositionSpan LineSpan)
{
    public Location ToLocation() => Location.Create(FilePath, Span, LineSpan);

    public static LocationInfo? From(Location? location) =>
        location is { SourceTree: not null }
            ? new LocationInfo(location.SourceTree.FilePath, location.SourceSpan, location.GetLineSpan().Span)
            : null;

    public static LocationInfo? From(ISymbol symbol) => From(symbol.Locations.FirstOrDefault());
}

/// <summary>An equatable diagnostic for pipeline models; reported by <see cref="FeaturePipeline"/>.</summary>
public readonly record struct DiagnosticInfo(
    DiagnosticDescriptor Descriptor,
    LocationInfo? Location,
    EquatableList<string> Arguments)
{
    public static DiagnosticInfo Create(DiagnosticDescriptor descriptor, ISymbol symbol, params string[] arguments) =>
        new(descriptor, LocationInfo.From(symbol), new EquatableList<string>(arguments));

    public Diagnostic ToDiagnostic() =>
        Diagnostic.Create(Descriptor, Location?.ToLocation() ?? Microsoft.CodeAnalysis.Location.None,
            Arguments.Cast<object>().ToArray());
}

/// <summary>What a feature extracted from one target: a model to emit, diagnostics to report, or both.</summary>
public readonly record struct Extracted<TModel>(TModel? Model, EquatableList<DiagnosticInfo> Diagnostics)
    where TModel : struct
{
    public static implicit operator Extracted<TModel>(TModel model) => new(model, new EquatableList<DiagnosticInfo>([]));

    public static Extracted<TModel> Skip { get; } = new(null, new EquatableList<DiagnosticInfo>([]));

    public static Extracted<TModel> Report(DiagnosticInfo diagnostic) =>
        new(null, new EquatableList<DiagnosticInfo>([diagnostic]));

    public Extracted<TResult> Select<TResult>(Func<TModel, TResult> map) where TResult : struct =>
        new(Model is { } model ? map(model) : null, Diagnostics);
}
