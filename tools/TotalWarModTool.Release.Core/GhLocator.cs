namespace TotalWarModTool.Release;

/// <summary>Finds the GitHub CLI. The tool never downloads it.</summary>
public static class GhLocator
{
    private const string ExecutableName = "gh.exe";

    /// <summary>PATH, then ProgramFiles\GitHub CLI, then the copy the Paradox tool downloaded. Null when none exists.</summary>
    public static string? Find(string? pathVariable = null, string? programFiles = null, string? roamingAppData = null)
    {
        foreach (var directory in (pathVariable ?? Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // A relative or empty entry would be looked up in the current folder. An invalid one never matches: File.Exists answers false.
            var folder = directory.Trim('"');
            var candidate = Path.Combine(folder, ExecutableName);
            if (Path.IsPathFullyQualified(folder) && File.Exists(candidate))
            {
                return candidate;
            }
        }

        var installed = Path.Combine(programFiles ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GitHub CLI", ExecutableName);
        if (File.Exists(installed))
        {
            return installed;
        }

        var downloaded = Path.Combine(
            roamingAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "ParadoxModTool", "tools", "gh", "bin", ExecutableName);
        return File.Exists(downloaded) ? downloaded : null;
    }
}
