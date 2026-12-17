namespace Majal;

#nullable enable

/// <summary>What <see cref="MajalContextGuard"/> does when a scope creates a second context of one type.</summary>
public enum MajalContextGuardMode
{
    /// <summary>Logs a warning (category <c>Majal.MajalContextGuard</c>) and carries on.</summary>
    Warn,

    /// <summary>Throws an <see cref="global::System.InvalidOperationException"/> from the second context's constructor.</summary>
    Throw
}

/// <summary>
/// Watches that a dependency injection scope (an HTTP request, a job) uses one <see cref="MajalDbContext{TLocale}"/> of
/// each type. A second one sees none of the first one's tracked changes and saves in a transaction of its own, which
/// splits one unit of work in two. Register it with <c>services.AddMajalContextGuard()</c>.
/// </summary>
public sealed class MajalContextGuard
{
    private readonly global::System.Collections.Generic.Dictionary<global::System.Type, global::System.WeakReference<object>> _seen = new();
    private readonly object _gate = new();
    private readonly MajalContextGuardMode _mode;
    private readonly global::Microsoft.Extensions.Logging.ILogger? _logger;

    /// <summary>Creates the guard of one scope.</summary>
    public MajalContextGuard(MajalContextGuardMode mode, global::Microsoft.Extensions.Logging.ILoggerFactory? loggers = null)
    {
        _mode = mode;
        _logger = (loggers ?? global::Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance)
            .CreateLogger("Majal.MajalContextGuard");
    }

    /// <summary>
    /// Notes that <paramref name="context"/> was created in the scope of <paramref name="services"/>, and warns or
    /// throws when the scope already has another context of its type. Contexts created from the root provider (a
    /// pooled context, or one from a singleton factory) aren't in a scope and are not counted.
    /// </summary>
    public static void Track(global::Microsoft.EntityFrameworkCore.DbContext context, global::System.IServiceProvider? services)
    {
        if (services is null) return;

        MajalContextGuard? guard;
        try
        {
            guard = services.GetService(typeof(MajalContextGuard)) as MajalContextGuard;
        }
        catch (global::System.InvalidOperationException)
        {
            return; // a scoped service asked of the root provider, with scope validation on
        }

        if (guard is null) return;
        if ((services.GetService(typeof(MajalContextGuardRoot)) as MajalContextGuardRoot)?.Guard == guard) return;
        guard.Add(context);
    }

    private void Add(global::Microsoft.EntityFrameworkCore.DbContext context)
    {
        var type = context.GetType();
        lock (_gate)
        {
            if (!_seen.TryGetValue(type, out var first) || !first.TryGetTarget(out var existing))
            {
                _seen[type] = new global::System.WeakReference<object>(context);
                return;
            }

            if (ReferenceEquals(existing, context)) return;
        }

        var message =
            $"A second {type.Name} was created in one scope. It sees none of the first one's tracked changes and saves in a " +
            "transaction of its own; inject the scope's context instead of creating another.";
        if (_mode == MajalContextGuardMode.Throw) throw new global::System.InvalidOperationException(message);
        global::Microsoft.Extensions.Logging.LoggerExtensions.LogWarning(_logger!, message);
    }
}

/// <summary>The root provider's <see cref="MajalContextGuard"/>, if it has one, so that contexts created there aren't counted.</summary>
public sealed class MajalContextGuardRoot(MajalContextGuard? guard)
{
    /// <summary>Gets the root provider's guard.</summary>
    public MajalContextGuard? Guard { get; } = guard;
}

/// <summary>Registers <see cref="MajalContextGuard"/>.</summary>
public static class MajalContextGuardServiceCollectionExtensions
{
    /// <summary>
    /// Watches that each scope uses one context of each <see cref="MajalDbContext{TLocale}"/> type: a second one is
    /// logged as a warning, or refused with <see cref="MajalContextGuardMode.Throw"/>.
    /// </summary>
    public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddMajalContextGuard(
        this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services,
        MajalContextGuardMode mode = MajalContextGuardMode.Warn)
    {
        if (services is null) throw new global::System.ArgumentNullException(nameof(services));

        global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddScoped(services,
            sp => new MajalContextGuard(mode,
                sp.GetService(typeof(global::Microsoft.Extensions.Logging.ILoggerFactory)) as global::Microsoft.Extensions.Logging.ILoggerFactory));
        global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services, sp =>
        {
            // A singleton is built from the root provider: what it resolves here is the root's own guard.
            try
            {
                return new MajalContextGuardRoot(sp.GetService(typeof(MajalContextGuard)) as MajalContextGuard);
            }
            catch (global::System.InvalidOperationException)
            {
                return new MajalContextGuardRoot(null);
            }
        });
        return services;
    }
}
