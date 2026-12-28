using System.IO;
using System.Runtime.InteropServices;
using TotalWarModTool.Logging;
using TotalWarModTool.Updates;

namespace TotalWarModTool.App;

/// <summary>The last thing the old version does. Runs in OnExit, after everything is saved.</summary>
internal sealed class UpdateLauncher(UpdatePaths paths, AppVersion installed, IProcessControl processes, IAppLog log)
{
    /// <summary>Never throws. <paramref name="showError"/> gets the reason only when neither the updater nor this app could be started.</summary>
    public void Start(PreparedUpdate update, string language, Action<string> showError)
    {
        try
        {
            UpdateAttempt.Write(paths, update.Version);
        }
        catch (Exception ex)
        {
            log.Warn($"The attempt file of update {update.Version} could not be written: {ex.Message}");
        }

        // Only the start itself: after it has succeeded, nothing may lead to the way back.
        int updater;
        try
        {
            var arguments = new ApplyUpdateArguments(ApplyUpdateArguments.CurrentProtocol, paths.InstallFolder, Environment.ProcessId,
                installed, update.Version, language);
            updater = processes.Start(Path.Combine(update.StagingFolder, UpdateProduct.ExecutableName), arguments.ToArguments());
        }
        catch (Exception ex)
        {
            log.Error("The updater could not be started.", ex);
            update.Dispose();
            ComeBack(update.Version, ex.Message, showError);
            return;
        }

        // The lock has to stay held until this process ends, and nobody else may keep a reference that long: without one the garbage
        // collector would close the lock file. The handle is never freed on purpose.
        _ = GCHandle.Alloc(update);
        log.Info($"The updater to version {update.Version} was started (process {updater}).");
    }

    private void ComeBack(AppVersion version, string reason, Action<string> showError)
    {
        int? restarted = null;
        try
        {
            restarted = processes.Start(Path.Combine(paths.InstallFolder, UpdateProduct.ExecutableName),
                UpdateStartArguments.ForFailed(version, UpdateStopReason.StartFailed));
        }
        catch (Exception ex)
        {
            log.Error("The app could not be started again either.", ex);
        }

        if (restarted is { } process)
        {
            log.Info($"The old version was started again (process {process}), because the update to version {version} could not begin.");
            return;
        }

        try
        {
            showError(reason);
        }
        catch (Exception ex)
        {
            log.Error("The failed update could not be shown.", ex);
        }

        // The user has been told: the next start must not report it a second time.
        UpdateAttempt.Remove(paths, version, log);
    }
}
