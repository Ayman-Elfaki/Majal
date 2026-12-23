using System.ComponentModel;

namespace Majal;

/// <summary>
/// A feature that runs in the background, on a <c>static partial class</c>: when <see cref="IJobs"/> is asked to, or on a schedule. A
/// <c>partial record</c> named <c>Input</c> says what the job needs, and the <see cref="HandleAttribute"/> method does the work.
/// </summary>
/// <remarks>
/// <para>A job runs as the application itself, in a unit of work of its own. It runs at least once, and in no particular
/// order: after a crash it may run again, so what it does outside the database has to bear that. What it saves is saved
/// once.</para>
/// <para>A refusal is the job's answer, so it is logged and the job is done. An exception runs it again later, a few times.</para>
/// <para>Waiting jobs are stored under the names of the module and the feature. Renaming either leaves them behind, and a
/// field added to the record has to be optional.</para>
/// </remarks>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class JobAttribute : Attribute
{
    /// <summary>
    /// When it runs by itself, as a cron expression: minute, hour, day of month, month and day of week, with seconds in front
    /// if there are six. Such a job needs no input.
    /// </summary>
    public string? Cron { get; set; }

    /// <summary>The time zone of <see cref="Cron"/>, like <c>Asia/Riyadh</c>; UTC by default.</summary>
    public string? TimeZone { get; set; }
}

/// <summary>The input of a <see cref="JobAttribute"/> feature. The generator implements it.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IJob;

/// <summary>
/// Hands work to the background. It goes out with the commit of the feature that asked for it, and not at all when the
/// feature is refused or fails, so it works only inside a feature that may change something.
/// </summary>
/// <remarks>
/// A job cannot be called off. Let it load what it is about and refuse, or decide nothing, when it no longer applies.
/// </remarks>
public interface IJobs
{
    /// <summary>Runs the job as soon as this unit of work has committed.</summary>
    void Enqueue(IJob job);

    /// <summary>Runs the job once <paramref name="delay"/> has passed.</summary>
    void Schedule(IJob job, TimeSpan delay);

    /// <summary>Runs the job at <paramref name="at"/>, or right away when that has passed.</summary>
    void Schedule(IJob job, DateTimeOffset at);
}
