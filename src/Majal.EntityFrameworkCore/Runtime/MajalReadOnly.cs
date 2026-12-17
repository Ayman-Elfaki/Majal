namespace Majal;

#nullable enable

/// <summary>
/// Says whether the current unit of work only reads, such as an HTTP <c>GET</c>. Register one as a scoped service and a
/// <see cref="MajalDbContext{TLocale}"/> created in that scope starts read-only (see
/// <see cref="IMajalReadOnlyContext.IsReadOnly"/>). With ASP.NET Core, <c>services.AddMajalReadOnlyRequests()</c>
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
    /// The <see cref="IMajalReadOnlyHint"/> of <paramref name="services"/>, if it has one. A scoped hint can't be resolved
    /// from the root provider (a pooled context's), which counts as having none.
    /// </summary>
    public static bool? HintFrom(global::System.IServiceProvider? services)
    {
        if (services is null) return null;
        try
        {
            return (services.GetService(typeof(IMajalReadOnlyHint)) as IMajalReadOnlyHint)?.IsReadOnly;
        }
        catch (global::System.InvalidOperationException)
        {
            return null;
        }
    }
}
