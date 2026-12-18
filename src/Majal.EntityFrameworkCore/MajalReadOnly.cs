namespace Majal;

#nullable enable

/// <summary>
/// Says whether the current unit of work only reads, such as an HTTP <c>GET</c>. Register one with
/// <c>services.AddMajalReadOnlyHint&lt;THint&gt;()</c> and a <see cref="MajalDbContext{TLocale}"/> created in a scope
/// starts read-only (see <see cref="IMajalReadOnlyContext.IsReadOnly"/>). With ASP.NET Core, <c>services.AddMajalReadOnlyRequests()</c>
/// registers one that treats <c>GET</c>, <c>HEAD</c> and <c>OPTIONS</c> requests as read-only.
/// </summary>
public interface IMajalReadOnlyHint
{
    /// <summary>Gets whether the current unit of work only reads.</summary>
    bool IsReadOnly { get; }
}

/// <summary>A context that can be read-only.</summary>
public interface IMajalReadOnlyContext
{
    /// <summary>
    /// Gets whether the context only reads: its queries don't track what they load, and <c>SaveChanges</c> throws a
    /// <see cref="MajalReadOnlyException"/>.
    /// </summary>
    bool IsReadOnly { get; }
}

/// <summary>Thrown when a read-only context (see <see cref="IMajalReadOnlyContext"/>) is asked to save.</summary>
public sealed class MajalReadOnlyException(string message) : global::System.InvalidOperationException(message);

/// <summary>Helpers for read-only contexts.</summary>
public static class MajalReadOnly
{
    /// <summary>Throws a <see cref="MajalReadOnlyException"/> when <paramref name="context"/> is read-only.</summary>
    public static void EnsureWritable(global::Microsoft.EntityFrameworkCore.DbContext? context)
    {
        if (context is IMajalReadOnlyContext { IsReadOnly: true })
            throw new MajalReadOnlyException(
                $"This {context.GetType().Name} is read-only (the request only reads, such as a GET), so it cannot save. " +
                "Write in a command, or set IsReadOnly to false for this context.");
    }

    /// <summary>
    /// The <see cref="IMajalReadOnlyHint"/> of <paramref name="services"/>, if it has one. The root provider (a pooled
    /// context's, or a singleton factory's) is in no unit of work and has none: a context made there takes its state
    /// from <c>Services</c>, set per lease.
    /// </summary>
    public static bool? HintFrom(global::System.IServiceProvider? services)
    {
        if (services is null) return null;
        try
        {
            if (services.GetService(typeof(IMajalReadOnlyHint)) is not IMajalReadOnlyHint hint) return null;
            if ((services.GetService(typeof(MajalReadOnlyHintRoot)) as MajalReadOnlyHintRoot)?.Hint == hint) return null;
            return hint.IsReadOnly;
        }
        catch (global::System.InvalidOperationException)
        {
            return null; // a scoped hint asked of the root provider, with scope validation on
        }
    }

    /// <summary>
    /// Registers <typeparamref name="THint"/> as the scoped <see cref="IMajalReadOnlyHint"/>, so contexts created in a
    /// scope it calls read-only start read-only.
    /// </summary>
    public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddMajalReadOnlyHint<THint>(
        this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)
        where THint : class, IMajalReadOnlyHint
    {
        if (services is null) throw new global::System.ArgumentNullException(nameof(services));

        global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddScoped<IMajalReadOnlyHint, THint>(services);
        global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services, sp =>
        {
            // A singleton is built from the root provider: what it resolves here is the root's own hint, which is in no
            // unit of work (a pooled context is created there, during whichever request comes first).
            try
            {
                return new MajalReadOnlyHintRoot(sp.GetService(typeof(IMajalReadOnlyHint)) as IMajalReadOnlyHint);
            }
            catch (global::System.InvalidOperationException)
            {
                return new MajalReadOnlyHintRoot(null);
            }
        });
        return services;
    }
}

/// <summary>The root provider's <see cref="IMajalReadOnlyHint"/>, if it has one, which <see cref="MajalReadOnly.HintFrom"/> ignores.</summary>
public sealed class MajalReadOnlyHintRoot(IMajalReadOnlyHint? hint)
{
    /// <summary>Gets the root provider's hint.</summary>
    public IMajalReadOnlyHint? Hint { get; } = hint;
}
