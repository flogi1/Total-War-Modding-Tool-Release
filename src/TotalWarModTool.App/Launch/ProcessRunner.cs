using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using TotalWarModTool.Launch;

namespace TotalWarModTool.App;

/// <summary>The real <see cref="IProcessRunner"/>: looks for running processes and starts the game detached.</summary>
public sealed class ProcessRunner : IProcessRunner
{
    public bool IsRunning(string processName)
    {
        var processes = Process.GetProcessesByName(processName);
        try
        {
            return processes.Length > 0;
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    public ProcessStart StartDetached(string executablePath, string argument, string workingDirectory, TimeSpan earlyExitWindow)
    {
        var info = new ProcessStartInfo
        {
            FileName = executablePath,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
        };
        info.ArgumentList.Add(argument);

        try
        {
            // Disposing the handle neither ends the process nor waits for it; the game keeps running on its own.
            using var process = Process.Start(info);
            if (process is null)
            {
                return new ProcessStart(false, null, "The process could not be started.");
            }

            return process.WaitForExit((int)earlyExitWindow.TotalMilliseconds)
                ? new ProcessStart(false, process.ExitCode, null)
                : new ProcessStart(true, null, null);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return new ProcessStart(false, null, ex.Message);
        }
    }
}
