using Cronos;

namespace Majal.Generators;

/// <summary>Reads a schedule with the library that also runs it, so both agree on what is valid.</summary>
internal static class CronText
{
    public static string? ErrorIn(string cron)
    {
        var fields = cron.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        if (fields is not (5 or 6)) return $"'{cron}' has {fields} fields instead of 5 (minute, hour, day of month, month, day of week) or 6 with seconds in front";
        try
        {
            CronExpression.Parse(cron, fields == 6 ? CronFormat.IncludeSeconds : CronFormat.Standard);
            return null;
        }
        catch (CronFormatException exception)
        {
            return $"'{cron}' is not a cron expression: {exception.Message}";
        }
    }
}
