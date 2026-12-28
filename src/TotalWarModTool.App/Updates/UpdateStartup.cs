using TotalWarModTool.Logging;
using TotalWarModTool.Updates;

namespace TotalWarModTool.App;

/// <summary>What a start of the app does about a preceding update.</summary>
internal sealed class UpdateStartup(
    UpdatePaths paths, AppVersion installed, UpdateStartInfo info, IProcessControl processes, IAppLog log, bool skipMarker)
{
    private readonly TaskCompletionSource _searched = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public UpdateStartInfo Info { get; } = info;

    /// <summary>In normal starts only; set by <see cref="WindowShown"/>.</summary>
    public AppVersion? Unfinished { get; private set; }

    /// <summary>Directly after Show(): the start signal, then the attempt file. Never throws.</summary>
    public void WindowShown()
    {
        if (Info.Applied is { } applied && !skipMarker)
        {
            try
            {
                UpdateStartMarker.Write(paths, applied, Environment.ProcessId);
            }
            catch (Exception ex)
            {
                log.Warn($"The start signal of update {applied} could not be written: {ex.Message}");
            }
        }

        if ((Info.Applied ?? Info.Failed ?? Info.Cancelled) is { } reported)
        {
            UpdateAttempt.Remove(paths, reported, log);
        }
        else
        {
            Unfinished = UpdateAttempt.FindUnfinished(paths, installed, processes, log);
            if (Unfinished is { } version)
            {
                log.Warn($"The update to version {version} was begun and never reported back.");
            }
        }

        _searched.TrySetResult();
    }

    /// <summary>After the report was shown: removes the attempt file.</summary>
    public void UnfinishedReported()
    {
        if (Unfinished is { } version)
        {
            UpdateAttempt.Remove(paths, version, log);
        }
    }

    /// <summary>On a pool thread, in normal starts only.</summary>
    public async Task CleanUpAsync()
    {
        if (Info.IsUpdateStart)
        {
            return;
        }

        // The clean-up holds the lock, and while it is held no unfinished attempt is found.
        await _searched.Task.ConfigureAwait(false);
        await Task.Run(() => UpdateCleanup.Run(paths, installed, log)).ConfigureAwait(false);
    }
}
