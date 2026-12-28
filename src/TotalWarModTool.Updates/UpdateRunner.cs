using TotalWarModTool.Logging;

namespace TotalWarModTool.Updates;

/// <summary>Processes for the update mode; replaced in tests.</summary>
public interface IProcessControl
{
    /// <summary>Processes of the app whose program file lies in <paramref name="folder"/>, without the own one.</summary>
    IReadOnlyList<int> FindInFolder(string folder, int ownPid);

    bool HasExited(int pid);

    /// <summary>
    /// Ends the process without waiting for it. Its child processes stay: the user may have opened an editor or the game from it. Throws if
    /// Windows refuses; nothing to do is no error.
    /// </summary>
    void Kill(int pid);

    /// <summary>Starts without additional rights and returns the process ID. Throws if the program cannot be started.</summary>
    int Start(string exe, IReadOnlyList<string> args);
}

public enum UpdateRunnerPhase
{
    Waiting,
    Swapping,
    Starting,
    Checking,
    RollingBack,
}

public interface IUpdateRunnerUi
{
    /// <summary><paramref name="waitingFor"/> is the number of open windows; 0 while waiting means that another update is running.</summary>
    void Status(UpdateRunnerPhase phase, int waitingFor);

    /// <summary><see langword="false"/> = cancel the update. <paramref name="count"/> as in <see cref="Status"/>.</summary>
    Task<bool> KeepWaitingAsync(int count);
}

public enum ApplyOutcome
{
    Applied = 0,
    Cancelled = 1,
    RolledBack = 2,

    /// <summary>
    /// The old version could not be brought back and nothing was started. <see cref="UpdatePaths.HasIncompleteBackup"/> tells the two usual
    /// cases apart. True: parts of the old version are only in the backup. False: the new version is complete in place, because its backup
    /// was not.
    /// <para>Both answers have rare exceptions; the log says what happened.</para>
    /// <para>
    /// True although the new version is complete as well: its program file or its install list was blocked, so the rollback did not get to
    /// move anything, or the marker of a backup that is no longer complete could not be removed. The program starts then, but further
    /// updates are refused.
    /// </para>
    /// <para>
    /// False although the new version is not in place: a part of the backup disappeared during the exchange, so that the old version came
    /// back with a gap or not at all, or the backup could not be marked and still holds parts of the old version.
    /// </para>
    /// </summary>
    RollbackFailed = 3,
}

/// <summary>
/// The update mode in the new exe: waits until the program does not run from its folder any more, swaps it, starts the new version and
/// waits for its start signal; otherwise goes back and starts the old version with the reason. Stays on the calling (UI) thread
/// (no ConfigureAwait(false)), so that the callbacks arrive there; the work with files and processes runs in Task.Run. For one run only.
/// </summary>
public sealed class UpdateRunner(
    ApplyUpdateArguments arguments,
    string staging,
    UpdatePaths paths,
    IAppLog log,
    IProcessControl processes,
    UpdateApplier applier,
    Func<TimeSpan, CancellationToken, Task>? delay = null,
    Func<string, bool>? canWrite = null,
    bool? elevated = null)
{
    // The limits count polls and not the clock, so the time the computer sleeps does not count.
    public static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(500);

    /// <summary>60 s.</summary>
    public const int PollsBeforeQuestion = 120;

    /// <summary>90 s.</summary>
    public const int PollsForStartSignal = 180;

    /// <summary>10 s.</summary>
    public const int PollsForExit = 20;

    /// <summary>For the old version only: a virus scanner may block its file for a moment after a rollback.</summary>
    private const int StartAttempts = 5;

    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;
    private readonly Func<string, bool> _canWrite = canWrite ?? UpdateInstallation.CanWrite;

    /// <summary>Kept from the first moment it can be had until the run ends.</summary>
    private UpdateLock? _lock;

    /// <summary>Remembered, because Windows can give the number of an ended process to a stranger.</summary>
    private bool _callerHasEnded;

    /// <summary>From here on, only the steps of the run itself know which version is in place.</summary>
    private bool _swapHasBegun;

    /// <summary>
    /// <paramref name="cancellation"/> works until the swap begins; from then on the run goes through to its end. An exception can only
    /// come before the swap has changed anything. The old version has then been started again without a reason
    /// (<see cref="UpdateStopReason.Unknown"/>), unless this run did not get the lock or the start failed too; the log says so.
    /// </summary>
    public async Task<ApplyOutcome> RunAsync(IUpdateRunnerUi ui, CancellationToken cancellation)
    {
        log.Info($"Update mode: {arguments.FromVersion} -> {arguments.ToVersion} in {paths.InstallFolder}");
        try
        {
            return await RunStepsAsync(ui, cancellation);
        }
        catch (Exception ex)
        {
            log.Error("Unexpected error in the update mode.", ex);
            if (!_swapHasBegun)
            {
                await StartOldAfterErrorAsync();
            }

            throw;
        }
        finally
        {
            _lock?.Dispose();
            _lock = null;
        }
    }

    private async Task<ApplyOutcome> RunStepsAsync(IUpdateRunnerUi ui, CancellationToken cancellation)
    {
        if (!await WaitForWindowsAsync(ui, cancellation))
        {
            if (!await WaitForLockOfCallerAsync())
            {
                log.Info("Cancelled without the lock, so nothing is started. Either another update is running, which may be exchanging the "
                    + "program right now, or the calling app did not close within 10 s.");
                return ApplyOutcome.Cancelled;
            }

            return await CancelAsync(UpdateStopReason.CancelledByUser);
        }

        // The old version checks both before the download; this is the last safeguard. The updater runs from a folder that every program
        // of the user can write to, so it must not work with administrator rights.
        if (elevated ?? Environment.IsPrivilegedProcess)
        {
            return await CancelAsync(UpdateStopReason.Elevated);
        }

        if (!await Task.Run(() => _canWrite(paths.InstallFolder)))
        {
            return await CancelAsync(UpdateStopReason.NotWritable);
        }

        if (cancellation.IsCancellationRequested)
        {
            return await CancelAsync(UpdateStopReason.CancelledByUser);
        }

        Show(ui, UpdateRunnerPhase.Swapping);
        _swapHasBegun = true;
        try
        {
            await Task.Run(() => applier.Swap(staging));
        }
        catch (UpdateApplyException ex)
        {
            // The applier has logged the cause.
            return ex.RolledBack ? await StartOldAfterFailureAsync(ex.Reason) : RollbackFailed();
        }

        if (await StartNewAsync(ui) is not { } problem)
        {
            log.Info("The new version is running, the update is done.");
            return ApplyOutcome.Applied;
        }

        log.Warn($"The new version does not run ({problem}).");
        Show(ui, UpdateRunnerPhase.RollingBack);
        try
        {
            await Task.Run(applier.Rollback);
        }
        catch (Exception ex)
        {
            log.Error("The rollback failed.", ex);
            return RollbackFailed();
        }

        return await StartOldAfterFailureAsync(problem);
    }

    /// <summary>True once this run holds the lock and no window is open any more. False if the user cancels.</summary>
    private async Task<bool> WaitForWindowsAsync(IUpdateRunnerUi ui, CancellationToken cancellation)
    {
        for (var polls = 0; ; polls++)
        {
            // Before counting: nobody can begin another update of this folder while the user closes the windows.
            var locked = await Task.Run(TryTakeLock);
            if (cancellation.IsCancellationRequested)
            {
                return false;
            }

            var count = await Task.Run(CountWindows);
            if (locked && count == 0)
            {
                return true;
            }

            Show(ui, UpdateRunnerPhase.Waiting, count);
            if (polls == PollsBeforeQuestion)
            {
                if (!await ui.KeepWaitingAsync(count))
                {
                    return false;
                }

                polls = 0;
            }

            try
            {
                await _delay(Poll, cancellation);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// After a cancellation or an unexpected error: whether this run holds the lock. The calling app keeps it until it has ended, so while
    /// it closes, the lock says nothing about another update, and giving up would leave the user without a program.
    /// </summary>
    private async Task<bool> WaitForLockOfCallerAsync()
    {
        var mayBeCaller = !await Task.Run(CallerHasEnded);

        // At least one more try: the user may have taken minutes for the answer.
        for (var polls = 0; !await Task.Run(TryTakeLock); polls++)
        {
            if (!mayBeCaller || polls == PollsForExit)
            {
                return false;
            }

            // Asked before the pause: Windows can report the end shortly before the lock is free.
            mayBeCaller = !await Task.Run(CallerHasEnded);
            await _delay(Poll, CancellationToken.None);
        }

        return true;
    }

    private bool TryTakeLock()
    {
        _lock ??= UpdateLock.TryAcquire(paths);
        return _lock is not null;
    }

    private int CountWindows()
    {
        var windows = processes.FindInFolder(paths.InstallFolder, Environment.ProcessId);

        // The calling app is not among them if its program file has another name, for example.
        var callerIsMissing = !CallerHasEnded() && !windows.Contains(arguments.WaitPid);
        return windows.Count + (callerIsMissing ? 1 : 0);
    }

    private bool CallerHasEnded() => _callerHasEnded = _callerHasEnded || processes.HasExited(arguments.WaitPid);

    /// <summary>
    /// Null once the new version runs, otherwise why it does not; its process has then been ended as far as possible. Never throws,
    /// because after the swap only the rollback helps, whatever went wrong.
    /// </summary>
    private async Task<UpdateStopReason?> StartNewAsync(IUpdateRunnerUi ui)
    {
        int? pid = null;
        UpdateStopReason? problem;
        try
        {
            Show(ui, UpdateRunnerPhase.Starting);
            pid = await Task.Run(() =>
            {
                RemoveOldMarker();
                return Start(UpdateStartArguments.ForApplied(arguments.ToVersion, arguments.FromVersion));
            });
            Show(ui, UpdateRunnerPhase.Checking);
            problem = await WaitForSignalAsync(pid.Value);
        }
        catch (Exception ex)
        {
            log.Error("The new version could not be started or watched.", ex);
            problem = UpdateStopReason.StartFailed;
        }

        if (problem is not null && pid is { } started)
        {
            await EndAsync(started);
        }

        return problem;
    }

    /// <summary>
    /// Null once the start signal is there. The signal comes when the window has been shown, so a version that stops before that, for
    /// example in a crash dialog, never sends it. A process that has already ended failed even with a signal: a version that crashes right
    /// after its window appears could never update itself again. Going back is harmless in comparison.
    /// </summary>
    private async Task<UpdateStopReason?> WaitForSignalAsync(int pid)
    {
        for (var polls = 0; ; polls++)
        {
            // The signal first: if the process ends in between, it counts as ended.
            var (signal, ended) = await Task.Run(() =>
                (UpdateStartMarker.IsFrom(paths, arguments.ToVersion, pid), processes.HasExited(pid)));
            if (ended)
            {
                return UpdateStopReason.StartFailed;
            }

            if (signal)
            {
                return null;
            }

            if (polls == PollsForStartSignal)
            {
                return UpdateStopReason.NoStartSignal;
            }

            await _delay(Poll, CancellationToken.None);
        }
    }

    /// <summary>
    /// Only the process this run has started: somebody could already work in another window of the new version. Whatever goes wrong here,
    /// the rollback also succeeds while the program still runs.
    /// </summary>
    private async Task EndAsync(int pid)
    {
        try
        {
            if (await Task.Run(() => processes.HasExited(pid)))
            {
                return;
            }

            await Task.Run(() => TryKill(pid));
            for (var polls = 0; !await Task.Run(() => processes.HasExited(pid)); polls++)
            {
                if (polls == PollsForExit)
                {
                    log.Warn($"The new version ({pid}) does not end.");
                    return;
                }

                await _delay(Poll, CancellationToken.None);
            }
        }
        catch (Exception ex)
        {
            log.Error($"The new version ({pid}) could not be watched while ending.", ex);
        }
    }

    private void TryKill(int pid)
    {
        try
        {
            processes.Kill(pid);
        }
        catch (Exception ex)
        {
            log.Warn($"Ending the new version ({pid}) reported an error: {ex.Message}");
        }
    }

    /// <summary>The signal of an earlier attempt. If it stays, its process ID gives it away.</summary>
    private void RemoveOldMarker()
    {
        try
        {
            File.Delete(paths.StartMarker(arguments.ToVersion));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Info("An old start signal stays: " + ex.Message);
        }
    }

    private async Task<ApplyOutcome> CancelAsync(UpdateStopReason reason)
    {
        log.Info($"Cancelled without any change ({reason}).");
        await StartOldAsync(UpdateStartArguments.ForCancelled(arguments.ToVersion, reason));
        return ApplyOutcome.Cancelled;
    }

    private async Task<ApplyOutcome> StartOldAfterFailureAsync(UpdateStopReason reason)
    {
        await StartOldAsync(UpdateStartArguments.ForFailed(arguments.ToVersion, reason));
        return ApplyOutcome.RolledBack;
    }

    /// <summary>
    /// The calling app has closed for the update, so without this the user would be left without a program. Never throws, so that it does
    /// not hide the error it follows.
    /// </summary>
    private async Task StartOldAfterErrorAsync()
    {
        try
        {
            // With the lock there is nothing to ask, and asking could fail like the run did.
            if (_lock is null && !await WaitForLockOfCallerAsync())
            {
                log.Warn("Nothing was changed, but without the lock nothing is started either.");
                return;
            }

            await StartOldAsync(UpdateStartArguments.ForFailed(arguments.ToVersion, UpdateStopReason.Unknown));
        }
        catch (Exception ex)
        {
            log.Error("The old version could not be started after the error.", ex);
        }
    }

    private ApplyOutcome RollbackFailed()
    {
        log.Error("The old version could not be brought back, nothing is started. The error before this one says why.");
        return ApplyOutcome.RollbackFailed;
    }

    private async Task StartOldAsync(IReadOnlyList<string> args)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await Task.Run(() => Start(args));
                return;
            }
            catch (Exception ex) when (attempt < StartAttempts)
            {
                log.Warn("The old version could not be started, trying again: " + ex.Message);
            }
            catch (Exception ex)
            {
                // The program is in place and the user can start it.
                log.Error("The old version could not be started.", ex);
                return;
            }

            await _delay(Poll, CancellationToken.None);
        }
    }

    private int Start(IReadOnlyList<string> args)
    {
        var pid = processes.Start(Path.Combine(paths.InstallFolder, UpdateProduct.ExecutableName), args);
        log.Info($"Started ({pid}): {string.Join(' ', args)}");
        return pid;
    }

    /// <summary>An error of the display must not stop an update halfway.</summary>
    private void Show(IUpdateRunnerUi ui, UpdateRunnerPhase phase, int waitingFor = 0)
    {
        try
        {
            ui.Status(phase, waitingFor);
        }
        catch (Exception ex)
        {
            log.Error($"The phase {phase} could not be shown.", ex);
        }
    }
}
