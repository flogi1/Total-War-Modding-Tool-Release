using System.ComponentModel;
using System.Diagnostics;

namespace TotalWarModTool.Updates;

/// <summary>Real processes on Windows.</summary>
public sealed class WindowsProcessControl : IProcessControl
{
    /// <summary>
    /// Everything this object has started, never disposed: Windows gives a process ID to somebody else only when no handle to the old
    /// process is left. Otherwise <see cref="Kill"/> could hit a stranger after the started program has crashed.
    /// </summary>
    private readonly List<Process> _started = [];

    public IReadOnlyList<int> FindInFolder(string folder, int ownPid)
    {
        var result = new List<int>();
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(UpdateProduct.ExecutableName)))
        {
            using (process)
            {
                if (process.Id != ownPid && IsOpenIn(ProgramFile(process), folder, () => process.HasExited))
                {
                    result.Add(process.Id);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Whether a process that Windows lists still counts. Windows lists a process for a moment after its end, sometimes with a path that
    /// cannot be read any more, so one that has ended does not count. That is asked last, because it can end while its path is read. If
    /// Windows refuses the answer, the process counts, to be on the safe side.
    /// </summary>
    internal static bool IsOpenIn(string? programFile, string folder, Func<bool> hasEnded)
    {
        if (!MayRunFrom(programFile, folder))
        {
            return false;
        }

        try
        {
            return !hasEnded();
        }
        catch (Win32Exception)
        {
            return true;
        }
    }

    /// <summary>
    /// Whether the program file lies directly in the folder, where the app always is. A comparison by prefix would miss an installation in
    /// the root of a drive and count copies in subfolders. Null, a path that cannot be read, counts as well, to be on the safe side.
    /// </summary>
    internal static bool MayRunFrom(string? programFile, string folder) =>
        programFile is null
        || string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(Path.GetFullPath(programFile)) ?? ""),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)),
            StringComparison.OrdinalIgnoreCase);

    public bool HasExited(int pid)
    {
        if (_started.Find(process => process.Id == pid) is { } own)
        {
            return own.HasExited;
        }

        try
        {
            using var process = Process.GetProcessById(pid);
            return process.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            // Win32Exception: access denied. It is not a process of the app but a stranger that got its number.
            return true;
        }
    }

    public void Kill(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            process.Kill();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // It has already ended.
        }
    }

    public int Start(string exe, IReadOnlyList<string> args)
    {
        // Not the folder of the program: Windows refuses to rename a folder that is the working directory of a process, and the staging
        // folder has to give way to a new attempt while an old updater still runs.
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory };
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        var process = Process.Start(info) ?? throw new InvalidOperationException("The process was not started.");
        _started.Add(process);
        return process.Id;
    }

    private static string? ProgramFile(Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }
}
