using TotalWarModTool.Logging;

namespace TotalWarModTool.Updates;

/// <summary>Removes what earlier updates of this installation left behind.</summary>
public static class UpdateCleanup
{
    /// <summary>
    /// For a start without update arguments. Does nothing while the lock is held, never throws. Removes the backup, the failed version and
    /// the version folders up to <paramref name="current"/>; what cannot be deleted stays for the next start. An incomplete
    /// backup always stays: it may be the only copy of the old version.
    /// </summary>
    public static void Run(UpdatePaths paths, AppVersion current, IAppLog log)
    {
        try
        {
            // While an update runs, the backup and the staging folder belong to it.
            using var updateLock = UpdateLock.TryAcquire(paths);
            if (updateLock is null)
            {
                log.Info("Update clean-up skipped: an update is running.");
                return;
            }

            if (paths.HasIncompleteBackup())
            {
                log.Warn("The backup of an interrupted update stays: " + paths.BackupFolder);
            }
            else
            {
                RetiredFolder.TryDelete(paths.BackupFolder, log);
            }

            RetiredFolder.TryDelete(paths.FailedFolder, log);
            foreach (var folder in Directory.GetDirectories(paths.OwnFolder))
            {
                if (AppVersion.TryParse(Path.GetFileName(folder), out var version) && version <= current)
                {
                    DeleteVersionFolder(folder, log);
                }
            }
        }
        catch (Exception ex)
        {
            log.Error("The update clean-up failed.", ex);
        }
    }

    /// <summary>
    /// An updater may still run from one of the staging folders inside, so each of them goes by the rule of <see cref="RetiredFolder"/>,
    /// and the version folder itself only after all of them are gone.
    /// </summary>
    private static void DeleteVersionFolder(string folder, IAppLog log)
    {
        if (Directory.GetDirectories(folder).All(inner => RetiredFolder.TryDelete(inner, log)))
        {
            RetiredFolder.TryDelete(folder, log);
        }
    }
}
