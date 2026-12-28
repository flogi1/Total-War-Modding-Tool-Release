using System.ComponentModel;
using System.Diagnostics;

namespace TotalWarModTool.Release.Tests;

/// <summary>A fact about this repository itself; skipped without git or outside of a repository.</summary>
public sealed class GitRepoFactAttribute : FactAttribute
{
    public GitRepoFactAttribute()
    {
        if (!IsAvailable())
        {
            Skip = "git is missing or the tests do not run inside the repository.";
        }
    }

    private static bool IsAvailable()
    {
        try
        {
            var start = new ProcessStartInfo("git")
            {
                WorkingDirectory = RepoRoot.Find(),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            start.ArgumentList.Add("rev-parse");
            start.ArgumentList.Add("--git-dir");
            using var process = Process.Start(start)!;
            process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode == 0;
        }
        catch (Exception exception) when (exception is Win32Exception or DirectoryNotFoundException)
        {
            return false;
        }
    }
}
