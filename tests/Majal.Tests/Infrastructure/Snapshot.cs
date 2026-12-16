using System.Runtime.CompilerServices;
using System.Text;

namespace Majal.Tests.Infrastructure;

/// <summary>
/// File-based snapshots of generated code. Each generated file is compared with
/// <c>Snapshots/Verified/{test}/{hint name}</c>, which is committed so a template change shows up as a diff.
/// Set <c>MAJAL_UPDATE_SNAPSHOTS=1</c> to rewrite the files after an intended change; a missing file is written and the
/// test fails once, so new snapshots are always looked at.
/// </summary>
public static class Snapshot
{
    private static bool Update => Environment.GetEnvironmentVariable("MAJAL_UPDATE_SNAPSHOTS") == "1";

    public static void Match(HarnessResult result, [CallerMemberName] string test = "",
        [CallerFilePath] string callerFile = "")
    {
        var directory = Path.Combine(Path.GetDirectoryName(callerFile)!, "Verified", test);
        var generated = result.GeneratedTrees
            .ToDictionary(t => Path.GetFileName(t.FilePath), t => Normalize(t.ToString()));

        var problems = new List<string>();

        if (Update && Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        Directory.CreateDirectory(directory);

        foreach (var (name, text) in generated.OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var path = Path.Combine(directory, name);
            if (!File.Exists(path))
            {
                File.WriteAllText(path, text, new UTF8Encoding(false));
                if (!Update) problems.Add($"new snapshot written: {name}");
                continue;
            }

            if (Normalize(File.ReadAllText(path)) != text) problems.Add($"changed: {name}");
        }

        foreach (var stale in Directory.GetFiles(directory).Select(Path.GetFileName))
        {
            if (!generated.ContainsKey(stale!)) problems.Add($"no longer generated: {stale}");
        }

        Assert.True(problems.Count == 0,
            $"Snapshot mismatch in {directory} (rerun with MAJAL_UPDATE_SNAPSHOTS=1 to accept):\n" +
            string.Join("\n", problems));
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n").TrimEnd() + "\n";
}
