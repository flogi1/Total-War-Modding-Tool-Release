using System.ComponentModel;
using System.Diagnostics;

namespace TotalWarModTool.Updates.Tests;

/// <summary>
/// A program that runs from <c>folder</c> under the app's name, so that its exe cannot be deleted: a copy of ping.exe that waits for about
/// a minute without a window. Disposing ends it.
/// </summary>
internal sealed class RunningProgram : IDisposable
{
    private readonly Process _process;
    private bool _disposed;

    public RunningProgram(string folder)
    {
        Directory.CreateDirectory(folder);
        var exe = Path.Combine(folder, UpdateProduct.ExecutableName);
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), exe, overwrite: true);
        _process = Process.Start(new ProcessStartInfo(exe, "-n 60 127.0.0.1")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            // As WindowsProcessControl does it. A program that runs in its own folder would also keep that folder from being renamed.
            WorkingDirectory = Environment.SystemDirectory,
        })!;
    }

    public int Id => _process.Id;

    public bool IsRunning => !_process.HasExited;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _process.Kill();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // It has ended by itself.
        }

        _process.WaitForExit(10_000);
        _process.Dispose();
    }
}
