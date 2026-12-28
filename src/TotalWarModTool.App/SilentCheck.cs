using System.Threading.Tasks;

namespace TotalWarModTool.App;

/// <summary>
/// Runs a silent background check one at a time: requests while it runs bring exactly one more run after it, and a request while it cannot run is
/// owed until <see cref="RetryOwed"/> finds that it can. Lives on the UI thread. The check handles its own failures.
/// </summary>
/// <param name="canRun">False while an operation runs or the workspace is busy.</param>
internal sealed class SilentCheck(Func<bool> canRun, Func<Task> check)
{
    // A flag of its own: the check can raise events before Current holds the running task.
    private bool _running;
    private bool _again;
    private bool _owed;

    /// <summary>The run started last.</summary>
    public Task Current { get; private set; } = Task.CompletedTask;

    public void Request()
    {
        if (_running)
        {
            _again = true;
            return;
        }

        _running = true;
        Current = RunAsync();
    }

    /// <summary>What the check read may be out of date because an operation runs now: it has to run again.</summary>
    public void Owe() => _owed = true;

    /// <summary>For every event after which the check may be able to run.</summary>
    public void RetryOwed()
    {
        if (_owed && canRun())
        {
            Request();
        }
    }

    private async Task RunAsync()
    {
        try
        {
            do
            {
                _again = false;
                _owed = !canRun();
                if (!_owed)
                {
                    await check();
                }
            }
            while (_again);
        }
        finally
        {
            _running = false;
        }
    }
}
