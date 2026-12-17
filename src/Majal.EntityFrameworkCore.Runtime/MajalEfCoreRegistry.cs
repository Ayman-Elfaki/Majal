namespace Majal;

/// <summary>
/// Registry where generated module initializers register EF Core model conventions (such as value object
/// converters from domain/app assemblies and optional Data Protection) so multi-project solutions discover them
/// without cross-assembly ambiguity.
/// </summary>
public static class MajalEfCoreRegistry
{
    private static readonly object Gate = new();

    private static readonly global::System.Collections.Generic.Dictionary<
        string,
        global::System.Action<global::Microsoft.EntityFrameworkCore.ModelConfigurationBuilder, global::System.IServiceProvider?>>
        Conventions = new(global::System.StringComparer.Ordinal);

    private static readonly global::System.Collections.Generic.Dictionary<
        string,
        global::System.Action<global::Microsoft.EntityFrameworkCore.ModelConfigurationBuilder>>
        ValueObjectRegistrations = new(global::System.StringComparer.Ordinal);

    /// <summary>Registers a model convention callback keyed by <paramref name="key"/> (idempotent across calls).</summary>
    public static void RegisterConvention(
        string key,
        global::System.Action<global::Microsoft.EntityFrameworkCore.ModelConfigurationBuilder, global::System.IServiceProvider?> configure)
    {
        if (string.IsNullOrEmpty(key)) throw new global::System.ArgumentException("Key cannot be null or empty.", nameof(key));
        if (configure is null) throw new global::System.ArgumentNullException(nameof(configure));

        lock (Gate)
        {
            Conventions[key] = configure;
        }
    }

    /// <summary>Registers a value-object convention callback keyed by <paramref name="key"/> (idempotent across calls).</summary>
    public static void RegisterValueObjects(
        string key,
        global::System.Action<global::Microsoft.EntityFrameworkCore.ModelConfigurationBuilder> configure)
    {
        if (string.IsNullOrEmpty(key)) throw new global::System.ArgumentException("Key cannot be null or empty.", nameof(key));
        if (configure is null) throw new global::System.ArgumentNullException(nameof(configure));

        lock (Gate)
        {
            ValueObjectRegistrations[key] = configure;
        }
    }

    internal static void ApplyConventions(
        global::Microsoft.EntityFrameworkCore.ModelConfigurationBuilder builder,
        global::System.IServiceProvider? services)
    {
        global::System.Action<global::Microsoft.EntityFrameworkCore.ModelConfigurationBuilder, global::System.IServiceProvider?>[] items;
        lock (Gate) items = global::System.Linq.Enumerable.ToArray(Conventions.Values);
        foreach (var item in items) item(builder, services);
    }

    internal static void ApplyValueObjects(global::Microsoft.EntityFrameworkCore.ModelConfigurationBuilder builder)
    {
        global::System.Action<global::Microsoft.EntityFrameworkCore.ModelConfigurationBuilder>[] items;
        lock (Gate) items = global::System.Linq.Enumerable.ToArray(ValueObjectRegistrations.Values);
        foreach (var item in items) item(builder);
    }
}
