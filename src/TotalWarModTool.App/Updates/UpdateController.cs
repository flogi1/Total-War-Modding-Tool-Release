using TotalWarModTool.Logging;
using TotalWarModTool.Operations;
using TotalWarModTool.Settings;
using TotalWarModTool.Updates;

namespace TotalWarModTool.App;

/// <summary>What the controller needs from the outside; replaced in tests.</summary>
internal sealed record UpdateServices(
    Func<CancellationToken, Task<UpdateCheckResult>> Check,
    Func<InstallProblem> CheckInstallation,
    Func<ReleaseInfo, IProgress<OperationProgress>, CancellationToken, Task<PrepareResult>> Prepare,
    Action<string> OpenUrl);

/// <summary>Search, download and the question about the restart. UI thread only.</summary>
internal sealed class UpdateController(
    UpdateServices services, UpdatePaths paths, AppVersion installed, GlobalSettings settings, IOperationRunner runner,
    IUpdateDialogs dialogs, UpdateOnClose onClose, Action closeWindow, string logDirectory, IAppLog log, AppTexts texts, TimeProvider time)
{
    private UpdateBarViewModel? _bar;

    // Counts the searches and installations the user started: a silent search that was overtaken by one changes nothing.
    private int _byHand;

    public UpdateBarViewModel Bar => _bar ??= new UpdateBarViewModel(texts, InstallAsync, OpenReleasePage, Skip);

    /// <summary>Silent. Does nothing when switched off or not due. Never throws.</summary>
    public async Task CheckAtStartAsync()
    {
        try
        {
            if (!settings.CheckForUpdatesAtStart || !UpdateSchedule.IsDue(settings.LastUpdateCheck, time.GetUtcNow()))
            {
                return;
            }

            var before = _byHand;
            var result = await Task.Run(() => services.Check(CancellationToken.None));
            if (result.Status == UpdateCheckStatus.Failed)
            {
                LogFailedSearch(result);
                return;
            }

            settings.LastUpdateCheck = time.GetUtcNow();
            if (before == _byHand
                && result is { Status: UpdateCheckStatus.UpdateAvailable, Release: { } release }
                && !UpdateSchedule.IsSkipped(release.Version, settings.SkippedUpdateVersion))
            {
                Bar.ShowAvailable(release, installed);
            }
        }
        catch (Exception ex)
        {
            log.Warn($"The search for updates at start failed: {ex.Message}");
        }
    }

    /// <summary>The menu entry: always ends with a message.</summary>
    public async Task CheckByHandAsync()
    {
        if (RefusedAsBusy())
        {
            return;
        }

        _byHand++;
        var outcome = await runner.RunAsync(texts.UpdateCheckRunning,
            (_, cancellation) => services.Check(cancellation).GetAwaiter().GetResult());

        // A failed run has been reported by the runner; a cancelled one needs no words.
        if (outcome.Status != OperationStatus.Completed || outcome.Value is not { } result)
        {
            return;
        }

        if (result.Status == UpdateCheckStatus.Failed)
        {
            LogFailedSearch(result);
            var message = UpdateMessages.Of(texts, result.Problem, result.Detail);
            if (result.Problem == UpdateCheckProblem.Unreadable)
            {
                Offer(message, release: null);
            }
            else
            {
                dialogs.ShowMessage(message);
            }

            return;
        }

        settings.LastUpdateCheck = time.GetUtcNow();
        if (result.Release is not { } found)
        {
            dialogs.ShowMessage(texts.UpdateCheckNoRelease);
        }
        else if (result.Status == UpdateCheckStatus.UpToDate)
        {
            dialogs.ShowMessage(texts.UpdateCheckUpToDate(installed.ToString()));
        }
        else
        {
            Bar.ShowAvailable(found, installed);
            switch (dialogs.AskAvailable(texts.UpdateBarAvailable(found.Version.ToString(), installed.ToString())))
            {
                case UpdateOffer.Install:
                    await InstallAsync(found);
                    break;
                case UpdateOffer.ReleasePage:
                    OpenReleasePage(found);
                    break;
            }
        }
    }

    public async Task InstallAsync(ReleaseInfo release)
    {
        if (RefusedAsBusy())
        {
            return;
        }

        _byHand++;
        var installation = services.CheckInstallation();
        if (installation != InstallProblem.None)
        {
            Refuse(UpdateMessages.Of(texts, installation, paths), installation == InstallProblem.AlreadyRunning, release);
            return;
        }

        // Holds the lock of the installation. It is kept here, not only in the outcome of the run, so that every way out releases it,
        // unless it was handed to onClose.
        PreparedUpdate? prepared = null;
        try
        {
            var megabytes = texts.UpdateDownloadMegabytes;
            var unpacking = texts.UpdateDownloadUnpacking;
            var outcome = await runner.RunAsync(texts.UpdateDownloadTitle, (progress, cancellation) =>
            {
                var answer = services.Prepare(release, new MegabyteProgress(progress, megabytes, unpacking), cancellation)
                    .GetAwaiter().GetResult();
                prepared = answer.Update;
                return answer;
            });
            if (outcome.Status != OperationStatus.Completed || outcome.Value is not { } result)
            {
                return;
            }

            if (result.Update is not { } update)
            {
                Refuse(UpdateMessages.Of(texts, result.Problem, result.Detail),
                    result.Problem is UpdateProblem.AlreadyRunning or UpdateProblem.Network, release);
                return;
            }

            if (!dialogs.AskRestart(texts.UpdateReadyMessage(update.Version.ToString())))
            {
                return;
            }

            onClose.Want(update);
            prepared = null;
            CloseForTheUpdate();
        }
        finally
        {
            prepared?.Dispose();
        }
    }

    /// <summary>Bar or dialog about the update before this start, or about one that never began.</summary>
    public void ReportStart(UpdateStartInfo info, AppVersion? unfinished)
    {
        if (info.Applied is { } applied)
        {
            Bar.ShowNote(() => texts.UpdateBarApplied(applied.ToString()));
        }
        // Only what the user did needs no explanation. A newer updater may stop for a reason this version does not know: that is a failure.
        else if (info.Cancelled is { } cancelled && info.Reason == UpdateStopReason.CancelledByUser)
        {
            Bar.ShowNote(() => texts.UpdateBarCancelled(cancelled.ToString()));
        }
        else if ((info.Cancelled ?? info.Failed) is { } failed)
        {
            Offer(texts.UpdateStartFailed(failed.ToString(), UpdateMessages.Of(texts, info.Reason, paths), logDirectory), release: null);
        }

        if (unfinished is { } version)
        {
            Offer(texts.UpdateStartUnfinished(version.ToString(), installed.ToString(), logDirectory), release: null);
        }
    }

    private bool RefusedAsBusy()
    {
        if (runner.IsRunning)
        {
            dialogs.ShowMessage(texts.ProjectBusy);
            return true;
        }

        return false;
    }

    // A wish must never outlive its attempt: a close that fails takes it back.
    private void CloseForTheUpdate()
    {
        try
        {
            closeWindow();
        }
        catch (Exception ex)
        {
            onClose.Withdraw();
            log.Error("The app could not be closed for the update.", ex);
            dialogs.ShowMessage(texts.OperationFailedMessage(texts.UpdateTitle, ex.Message));
        }
    }

    // A passing obstacle is only told; anything else also leads to the download by hand.
    private void Refuse(string reason, bool passing, ReleaseInfo release)
    {
        if (passing)
        {
            dialogs.ShowMessage(reason);
        }
        else
        {
            Offer(texts.UpdateOfferPage(reason), release);
        }
    }

    private void Offer(string message, ReleaseInfo? release)
    {
        if (dialogs.OfferReleasePage(message))
        {
            OpenReleasePage(release);
        }
    }

    private void OpenReleasePage(ReleaseInfo? release)
    {
        // The address comes from the answer of the server, so only one on GitHub is opened.
        var address = release is not null && ReleaseParser.IsGitHubUrl(release.HtmlUrl) ? release.HtmlUrl : UpdateProduct.ReleasesPage;
        try
        {
            services.OpenUrl(address);
        }
        catch (Exception ex)
        {
            log.Warn($"The release page could not be opened: {ex.Message}");
            dialogs.ShowMessage(texts.UpdatePageFailed(address));
        }
    }

    private void Skip(ReleaseInfo release) => settings.SkippedUpdateVersion = release.Version.ToString();

    private void LogFailedSearch(UpdateCheckResult result) =>
        log.Warn($"The search for updates failed: {result.Problem} {result.Detail}");
}
