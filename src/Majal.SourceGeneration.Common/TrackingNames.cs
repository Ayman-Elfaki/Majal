// ReSharper disable once CheckNamespace
namespace System.Runtime.CompilerServices;

/// <summary>Step names for incrementality tests (<c>GeneratorRunResult.TrackedSteps</c>).</summary>
public static class TrackingNames
{
    /// <summary>Facts read from the symbol of one attributed target.</summary>
    public const string Extract = nameof(Extract);

    /// <summary>Facts combined with options into the model to emit.</summary>
    public const string Resolve = nameof(Resolve);

    /// <summary>The slice of <c>MajalOptions</c> a feature reads.</summary>
    public const string Options = nameof(Options);
}
