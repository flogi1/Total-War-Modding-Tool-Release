using TotalWarModTool.Logging;
using TotalWarModTool.Storage;

namespace TotalWarModTool.Updates;

/// <summary>Tells the old version that an updater died before it could start anything again.</summary>
public static class UpdateAttempt
{
    /// <summary>Throws if the file cannot be written; the caller logs that and goes on.</summary>
    public static void Write(UpdatePaths paths, AppVersion version) => AtomicFile.WriteAllText(paths.AttemptFile(version), "");

    /// <summary>
    /// Needs no lock (the updater may hold it). Never throws. A file that stays would be reported as unfinished at the next start, so a
    /// short lock of a virus scanner is waited out; only briefly, because this runs on the UI thread at start.
    /// </summary>
    public static void Remove(UpdatePaths paths, AppVersion version, IAppLog log)
    {
        try
        {
            FileRetry.Run(() =>
            {
                var file = paths.AttemptFile(version);
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }, attempts: 3, TimeSpan.FromMilliseconds(50));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warn($"The attempt file of update {version} could not be removed: {ex.Message}");
        }
    }

    /// <summary>
    /// The highest version above <paramref name="current"/> whose update was begun and never reported back. Null while the lock is held
    /// or a program still runs from that staging folder: then the update is going on. Never throws.
    /// </summary>
    public static AppVersion? FindUnfinished(UpdatePaths paths, AppVersion current, IProcessControl processes, IAppLog log)
    {
        try
        {
            // Before the lock: taking it would create the folder.
            if (!Directory.Exists(paths.OwnFolder) || HighestAttempt(paths, current) is not { } version)
            {
                return null;
            }

            if (UpdateLock.IsHeld(paths))
            {
                log.Info($"The begun update to version {version} is not reported: the lock of this installation is held.");
                return null;
            }

            if (processes.FindInFolder(paths.StagingFolder(version), Environment.ProcessId).Count > 0)
            {
                log.Info($"The begun update to version {version} is not reported: a program runs, or may run, from its staging folder.");
                return null;
            }

            return version;
        }
        catch (Exception ex)
        {
            log.Error("The search for an unfinished update failed.", ex);
            return null;
        }
    }

    private static AppVersion? HighestAttempt(UpdatePaths paths, AppVersion current)
    {
        AppVersion? highest = null;
        foreach (var folder in Directory.GetDirectories(paths.OwnFolder))
        {
            if (AppVersion.TryParse(Path.GetFileName(folder), out var version)
                && version > current
                && (highest is null || version > highest.Value)
                && File.Exists(paths.AttemptFile(version)))
            {
                highest = version;
            }
        }

        return highest;
    }
}
