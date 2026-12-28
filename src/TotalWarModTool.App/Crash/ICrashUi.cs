namespace TotalWarModTool.App;

/// <summary>The windows of the crash handling. Everything but <see cref="Post"/> and <see cref="ShowFallback"/> is called on the UI thread only.</summary>
public interface ICrashUi
{
    bool IsUiThread { get; }

    /// <summary>Queues the action for the UI thread and returns at once. Any thread.</summary>
    void Post(Action action);

    /// <summary>The dialog for this error, not shown yet.</summary>
    ICrashDialog Create(CrashInfo info);

    /// <summary>A plain message box of Windows with the fatal text. Any thread, returns when it is closed.</summary>
    void ShowFallback();
}

public interface ICrashDialog
{
    /// <summary>Returns when the dialog is closed.</summary>
    void ShowModal();

    void SwitchToFatal(CrashInfo info);

    /// <summary>Returns when the dialog is closed, and keeps the UI thread pumping until then.</summary>
    void WaitUntilClosed();

    event EventHandler? Closed;
}
