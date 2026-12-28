using System.Collections.Concurrent;
using System.Threading;

namespace TotalWarModTool.App.Tests;

/// <summary>Stands in for the windows of the crash handling. The thread that creates it is the UI thread; the test runs what was posted.</summary>
internal sealed class FakeCrashUi : ICrashUi
{
    private readonly int _uiThread = Environment.CurrentManagedThreadId;
    private readonly ConcurrentQueue<Action> _posted = new();
    private readonly SemaphoreSlim _arrived = new(0);
    private int _fallbacks;

    public List<FakeCrashDialog> Dialogs { get; } = [];

    public int Fallbacks => _fallbacks;

    /// <summary>Runs while a dialog is shown; the dialog closes when it returns.</summary>
    public Action<FakeCrashDialog>? WhileShown { get; set; }

    public bool FailShow { get; set; }

    public bool FailPost { get; set; }

    public bool IsUiThread => Environment.CurrentManagedThreadId == _uiThread;

    public void Post(Action action)
    {
        if (FailPost)
        {
            throw new InvalidOperationException("the UI thread is gone");
        }

        _posted.Enqueue(action);
        _arrived.Release();
    }

    /// <summary>Blocks until another thread has posted something.</summary>
    public void AwaitPost() => _arrived.Wait();

    public void RunPosted()
    {
        while (_posted.TryDequeue(out var action))
        {
            action();
        }
    }

    public ICrashDialog Create(CrashInfo info)
    {
        var dialog = new FakeCrashDialog(this, info);
        Dialogs.Add(dialog);
        return dialog;
    }

    public void ShowFallback() => Interlocked.Increment(ref _fallbacks);
}

internal sealed class FakeCrashDialog(FakeCrashUi ui, CrashInfo info) : ICrashDialog
{
    public CrashInfo Info { get; } = info;

    public List<CrashInfo> Switches { get; } = [];

    public int Waits { get; private set; }

    public event EventHandler? Closed;

    public void ShowModal()
    {
        if (ui.FailShow)
        {
            throw new InvalidOperationException("no ui");
        }

        ui.WhileShown?.Invoke(this);
        Closed?.Invoke(this, EventArgs.Empty);
    }

    public void SwitchToFatal(CrashInfo info) => Switches.Add(info);

    public void WaitUntilClosed() => Waits++;
}
