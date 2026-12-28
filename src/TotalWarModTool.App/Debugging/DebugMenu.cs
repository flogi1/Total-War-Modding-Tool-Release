#if DEBUG
using System.IO;
using System.Windows.Controls;
using System.Windows.Input;
using TotalWarModTool.Operations;

namespace TotalWarModTool.App.Debugging;

/// <summary>
/// The menu "Debug", which tries out the crash dialog and the progress window. This file is only compiled into the debug build. No user sees
/// the menu, so its texts are not in the language files: the release build would have keys there that nothing asks for.
/// </summary>
internal static class DebugMenu
{
    public static void AttachTo(Menu menu, IOperationRunner runner)
    {
        var commands = new DebugCommands(runner);
        var debug = new MenuItem { Header = "Debug" };
        debug.Items.Add(new MenuItem { Header = "Throw test exception", Command = commands.Throw });
        debug.Items.Add(new MenuItem { Header = DebugCommands.SlowTitle, Command = commands.Slow });
        debug.Items.Add(new MenuItem { Header = DebugCommands.FailTitle, Command = commands.Fail });
        menu.Items.Add(debug);
    }
}

internal sealed class DebugCommands(IOperationRunner runner)
{
    public const string SlowTitle = "Run slow operation";
    public const string FailTitle = "Run failing operation";

    private const int SlowStepCount = 100;
    private static readonly TimeSpan SlowStepDelay = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan FailDelay = TimeSpan.FromSeconds(1);

    /// <summary>Throws on the UI thread, to try out the global exception handling and the crash dialog.</summary>
    public ICommand Throw { get; } = new RelayCommand(() => throw new InvalidOperationException("Debug test exception"));

    /// <summary>A five-second operation with a progress count, to try out the progress window and Cancel.</summary>
    public ICommand Slow { get; } = new RelayCommand(async () => await runner.RunAsync(SlowTitle, RunSlowWork));

    /// <summary>An operation that fails after one second, to try out the error report of the progress runner.</summary>
    public ICommand Fail { get; } = new RelayCommand(async () => await runner.RunAsync<int>(FailTitle, RunFailingWork));

    // Waits on the token instead of sleeping, so Cancel ends the run at once. Returns the steps done, which is also the partial result after a cancel.
    private static int RunSlowWork(IProgress<OperationProgress> progress, CancellationToken cancellation)
    {
        var done = 0;
        while (done < SlowStepCount && !cancellation.WaitHandle.WaitOne(SlowStepDelay))
        {
            done++;
            progress.Report(new OperationProgress(done, SlowStepCount, $"step {done}"));
        }

        return done;
    }

    private static int RunFailingWork(IProgress<OperationProgress> progress, CancellationToken cancellation)
    {
        Thread.Sleep(FailDelay);
        throw new IOException("Debug failure");
    }
}
#endif
