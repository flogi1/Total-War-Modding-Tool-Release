using System.Threading;
using System.Threading.Tasks;
using TotalWarModTool.Logging;
using TotalWarModTool.Updates;

namespace TotalWarModTool.App;

internal interface IUpdateModeView
{
    void ShowText(string text);

    /// <summary>From here on neither Cancel nor the close box does anything.</summary>
    void DisableCancel();

    bool AskKeepWaiting(string message);

    void ShowError(string message);
}

/// <summary>The course of the update mode without a window. Everything runs on the UI thread. For one run only.</summary>
internal sealed class UpdateModeSession(
    Func<IUpdateRunnerUi, CancellationToken, Task<ApplyOutcome>> run,
    IUpdateModeView view,
    UpdatePaths paths,
    string logDirectory,
    IAppLog log,
    AppTexts texts) : IUpdateRunnerUi
{
    // Never disposed: the window can still ask for a cancel while the last error is shown, and without a timer there is nothing to free.
    private readonly CancellationTokenSource _cancellation = new();

    /// <summary>From Swapping until the end: Windows must not end the session.</summary>
    public bool MustNotEnd { get; private set; }

    /// <summary>From the end of the run on, also while its error is still shown.</summary>
    public bool RunHasEnded { get; private set; }

    /// <summary>
    /// Works until the swap begins. The runner looks at the cancellation in the same turn of the UI thread in which it reports the swap,
    /// so after this call no swap can begin any more.
    /// </summary>
    public void RequestCancel()
    {
        if (MustNotEnd || _cancellation.IsCancellationRequested)
        {
            return;
        }

        // The runner can take 10 s for the cancel without reporting a phase.
        view.ShowText(texts.ProgressCancelling);
        view.DisableCancel();
        _cancellation.Cancel();
    }

    /// <summary>The exit code. Never throws.</summary>
    public async Task<int> RunAsync()
    {
        ApplyOutcome? outcome = null;
        try
        {
            outcome = await run(this, _cancellation.Token);
        }
        catch (Exception ex)
        {
            log.Error("The update mode ended with an error, nothing was changed.", ex);
        }

        // Before the error is shown: that message may stay open for hours, and there is nothing left to protect.
        MustNotEnd = false;
        RunHasEnded = true;
        ShowErrorOf(outcome);
        return outcome is { } ended ? (int)ended : UpdateMode.NothingChanged;
    }

    void IUpdateRunnerUi.Status(UpdateRunnerPhase phase, int waitingFor)
    {
        if (phase != UpdateRunnerPhase.Waiting)
        {
            // First, so that a failing window cannot leave the swap unprotected.
            MustNotEnd = true;
            view.DisableCancel();
        }
        else if (_cancellation.IsCancellationRequested)
        {
            // The window keeps saying that it is being cancelled.
            return;
        }

        view.ShowText(UpdateMessages.Of(texts, phase, waitingFor));
    }

    Task<bool> IUpdateRunnerUi.KeepWaitingAsync(int count)
    {
        var keepWaiting = view.AskKeepWaiting(count == 0 ? texts.UpdateApplyKeepWaitingOther : texts.UpdateApplyKeepWaiting(count));
        if (!keepWaiting)
        {
            RequestCancel();
        }

        return Task.FromResult(keepWaiting);
    }

    /// <summary>Only what no started app can tell: after the other outcomes, the app that was started says what happened.</summary>
    private void ShowErrorOf(ApplyOutcome? outcome)
    {
        try
        {
            switch (outcome)
            {
                case null:
                    view.ShowError(texts.UpdateApplyUnexpected(logDirectory));
                    break;
                case ApplyOutcome.RollbackFailed:
                    view.ShowError(paths.HasIncompleteBackup()
                        ? texts.UpdateApplyOldInBackup(paths.BackupFolder, logDirectory)
                        : texts.UpdateApplyNewInPlace(paths.InstallFolder, logDirectory));
                    break;
            }
        }
        catch (Exception ex)
        {
            log.Error("The result of the update could not be shown.", ex);
        }
    }
}
