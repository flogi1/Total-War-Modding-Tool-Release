using TotalWarModTool.Logging;

namespace TotalWarModTool.Updates;

/// <summary>A swap that did not happen. RolledBack false: the old version is only in the backup folder.</summary>
public sealed class UpdateApplyException(UpdateStopReason reason, bool rolledBack, string message, Exception? inner)
    : Exception(message, inner)
{
    public UpdateStopReason Reason { get; } = reason;

    /// <summary>True: the old version is in place and complete, because nothing was changed or because everything came back.</summary>
    public bool RolledBack { get; } = rolledBack;
}

/// <summary>
/// Exchanges the program in its folder: the old version moves to the backup folder inside it, the new one is copied from the staging
/// folder. Only the entries of the two install lists are touched, so files of the user stay. The caller holds the
/// <see cref="UpdateLock"/> and has made sure that the program is not running.
/// <para>
/// The computer can switch off between any two steps, and nobody repairs the folder afterwards. Two rules keep that harmless:
/// </para>
/// <para>
/// 1. The backup carries a marker from before the first move until the new version is completely on the disk, and again during a
/// rollback. Neither the clean-up nor a later update removes a marked backup with anything in it, because it may be the only copy of the
/// old version. With the marker alone it is a leftover like any other (<see cref="UpdatePaths.HasIncompleteBackup"/>).
/// </para>
/// <para>
/// 2. The program file is the first to go and the last to come, in both directions, and it always comes by a rename, never half
/// written. A folder that is only half exchanged has none, so nobody can start a mix of two versions.
/// </para>
/// </summary>
public sealed class UpdateApplier(UpdatePaths paths, IAppLog log, int attempts = 10, TimeSpan? retryDelay = null)
{
    /// <summary>
    /// The new program file in <see cref="UpdatePaths.FailedFolder"/> until it is completely written. That folder belongs to the updater, so
    /// no file of the user can have the name, and whatever a crash leaves there goes with the folder at the next clean-up or update.
    /// </summary>
    private const string UnfinishedProgramName = UpdateProduct.ExecutableName + ".new";

    /// <summary>What <see cref="Swap"/> has moved to the backup. An entry that was missing before is not in it.</summary>
    private readonly List<string> _moved = [];

    /// <summary>Tests only: called before every attempt to copy a file, with the path relative to the staging folder.</summary>
    internal Action<string>? BeforeCopyFile { get; init; }

    /// <summary>
    /// Afterwards the new version is in place and the old one in the backup folder. Every failure is an
    /// <see cref="UpdateApplyException"/>.
    /// </summary>
    public void Swap(string staging)
    {
        log.Info($"Swapping the program: {staging} -> {paths.InstallFolder}");
        var (oldEntries, newEntries) = Prepare(staging);

        _moved.Clear();
        var copying = false;
        try
        {
            foreach (var name in ExistingEntries(oldEntries, paths.InstallFolder).OrderByDescending(IsProgram))
            {
                Move(name, paths.InstallFolder, paths.BackupFolder);
                _moved.Add(name);
            }

            copying = true;

            // By the list and not by what lies in the staging folder: only listed names were checked against the files of the user.
            foreach (var name in newEntries.Where(name => !IsProgram(name)))
            {
                Copy(staging, name);
            }

            CopyProgram(staging);

            // Last: from here on the backup may be deleted.
            Retry(() => File.Delete(paths.IncompleteMarker));
        }
        catch (Exception ex)
        {
            log.Error("The swap failed, going back to the old version.", ex);

            // Before the first copy, everything with the name of a new entry still belongs to the old version.
            var rolledBack = TryRestore(copying ? newEntries : []);
            throw new UpdateApplyException(UpdateStopReason.FileError, rolledBack, ex.Message, ex);
        }

        // Empty now: the program file has left it.
        RetiredFolder.TryDelete(paths.FailedFolder, log, attempts, retryDelay);
        log.Info("The new version is in place.");
    }

    /// <summary>
    /// After a complete swap by this object: brings the old version back, also while the new one still runs. Throws if that does not
    /// succeed completely; what is missing is then in the backup folder, which keeps its marker. If the backup is no longer complete, it
    /// throws before anything is moved: the new version is then the only complete one, and the rest of the backup may be cleaned up.
    /// </summary>
    public void Rollback()
    {
        log.Info("Going back to the old version.");

        // Before the check, so that no clean-up takes the backup apart in between.
        var marked = MarkBackup();

        // Since the swap the backup had no marker, so somebody may have cleaned it up, and a virus scanner can take files at any time.
        var missing = _moved.Union([UpdateProduct.ExecutableName, UpdateProduct.InstallListName], StringComparer.OrdinalIgnoreCase)
            .Where(name => !Path.Exists(Path.Combine(paths.BackupFolder, name)))
            .ToList();
        if (missing.Count > 0)
        {
            if (marked)
            {
                UnmarkBackup();
            }

            throw new IOException("The backup is not complete, the new version stays. Missing: " + string.Join(", ", missing));
        }

        IReadOnlyList<string>? newEntries = null;
        Retry(() => newEntries = InstallList.Read(paths.InstallFolder));
        Restore(newEntries ?? throw new IOException($"{UpdateProduct.InstallListName} of the new version is missing."));
    }

    /// <summary>
    /// Everything that can be refused while the program is still untouched, then an empty, marked backup folder. Returns the entries of
    /// the old and of the new version.
    /// </summary>
    private (IReadOnlyList<string> Old, IReadOnlyList<string> New) Prepare(string staging)
    {
        try
        {
            IReadOnlyList<string>? oldEntries = null;
            IReadOnlyList<string>? newEntries = null;
            Retry(() => oldEntries = InstallList.Read(paths.InstallFolder));
            Retry(() => newEntries = InstallList.Read(staging));
            if (oldEntries is null || newEntries is null)
            {
                // A development folder, for example: nobody knows what belongs to the program.
                throw Refused(UpdateStopReason.NoInstallList, $"{UpdateProduct.InstallListName} is missing.");
            }

            var foreign = ExistingEntries(newEntries.Except(oldEntries, StringComparer.OrdinalIgnoreCase), paths.InstallFolder);
            if (foreign.Count > 0)
            {
                throw Refused(UpdateStopReason.ForeignEntries,
                    "Files of the user have names of the new version: " + string.Join(", ", foreign));
            }

            var absent = newEntries.Union([UpdateProduct.ExecutableName], StringComparer.OrdinalIgnoreCase)
                .Where(name => !Path.Exists(Path.Combine(staging, name)))
                .ToList();
            if (absent.Count > 0)
            {
                throw new IOException("The new version is not complete. Missing: " + string.Join(", ", absent));
            }

            if (paths.HasIncompleteBackup())
            {
                throw Refused(UpdateStopReason.IncompleteBackup, "An interrupted update left its backup in " + paths.BackupFolder);
            }

            // Leftovers of an earlier update, then the new backup, which has its marker before anything moves into it.
            RetiredFolder.Delete(paths.FailedFolder, attempts, retryDelay);
            RetiredFolder.Delete(paths.BackupFolder, attempts, retryDelay);
            Retry(() => Directory.CreateDirectory(paths.BackupFolder));
            Retry(WriteMarker);
            return (oldEntries, newEntries);
        }
        catch (Exception ex) when (ex is not UpdateApplyException)
        {
            log.Error("The swap could not be prepared, nothing was changed.", ex);
            throw new UpdateApplyException(UpdateStopReason.FileError, rolledBack: true, ex.Message, ex);
        }
    }

    private UpdateApplyException Refused(UpdateStopReason reason, string message)
    {
        log.Warn($"Swap refused ({reason}): {message}");
        return new UpdateApplyException(reason, rolledBack: true, message, null);
    }

    private bool TryRestore(IReadOnlyList<string> newEntries)
    {
        try
        {
            MarkBackup();
            Restore(newEntries);
            return true;
        }
        catch (Exception ex)
        {
            log.Error("The rollback failed, what is missing of the old version is in " + paths.BackupFolder, ex);
            return false;
        }
    }

    /// <summary>The first step of every rollback: from now on the backup is taken apart. True if this call wrote the marker.</summary>
    private bool MarkBackup()
    {
        try
        {
            if (Directory.Exists(paths.BackupFolder) && !File.Exists(paths.IncompleteMarker))
            {
                Retry(WriteMarker);
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It only protects against a later clean-up. Bringing the old version back is worth more.
            log.Warn("The backup could not be marked: " + ex.Message);
        }

        return false;
    }

    /// <summary>For a backup that turned out to be no copy of the old version: with the marker it would refuse every later update.</summary>
    private void UnmarkBackup()
    {
        try
        {
            Retry(() => File.Delete(paths.IncompleteMarker));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warn($"The marker could not be removed, updates are refused while it is in {paths.BackupFolder}: {ex.Message}");
        }
    }

    /// <summary>
    /// Moves the new version out of the way, then the old one back. Moves only: a running program can be moved but not deleted. Throws if
    /// a part of the old version did not come back; then nothing is deleted either.
    /// </summary>
    private void Restore(IReadOnlyList<string> newEntries)
    {
        foreach (var name in ExistingEntries(newEntries, paths.InstallFolder).OrderByDescending(IsProgram))
        {
            Retry(() => Directory.CreateDirectory(paths.FailedFolder));
            Move(name, paths.InstallFolder, paths.FailedFolder);
        }

        // Without the folder there is nothing to bring back; whether anything should have been in it is checked below.
        var oldEntries = (Directory.Exists(paths.BackupFolder) ? Directory.GetFileSystemEntries(paths.BackupFolder) : [])
            .Select(entry => Path.GetFileName(entry))
            .Where(name => name != UpdatePaths.IncompleteMarkerName);
        foreach (var name in oldEntries.OrderBy(IsProgram))
        {
            Move(name, paths.BackupFolder, paths.InstallFolder);
        }

        var lost = _moved.Where(name => !Path.Exists(Path.Combine(paths.InstallFolder, name))).ToList();
        if (lost.Count > 0)
        {
            throw new IOException("Parts of the old version did not come back: " + string.Join(", ", lost));
        }

        // The old version is complete. Nothing from here on makes the rollback a failure.
        log.Info("The old version is back.");
        if (!RetiredFolder.TryDelete(paths.BackupFolder, log, attempts, retryDelay))
        {
            log.Warn("The empty backup could not be removed, the next clean-up or update tries again: " + paths.BackupFolder);
        }

        RetiredFolder.TryDelete(paths.FailedFolder, log, attempts, retryDelay);
    }

    private static List<string> ExistingEntries(IEnumerable<string> names, string folder) =>
        names.Where(name => Path.Exists(Path.Combine(folder, name))).ToList();

    private static bool IsProgram(string name) => string.Equals(name, UpdateProduct.ExecutableName, StringComparison.OrdinalIgnoreCase);

    private void WriteMarker() => File.WriteAllText(paths.IncompleteMarker, "");

    /// <summary>Renames a file or a folder within the program folder, which happens completely or not at all.</summary>
    private void Move(string name, string from, string to)
    {
        var source = Path.Combine(from, name);
        var target = Path.Combine(to, name);
        Retry(() =>
        {
            if (Directory.Exists(source))
            {
                Directory.Move(source, target);
            }
            else
            {
                File.Move(source, target);
            }
        });
    }

    /// <summary>Copies a file, or a folder with everything in it. A name that does not exist in the staging folder is an error.</summary>
    private void Copy(string staging, string name)
    {
        var source = Path.Combine(staging, name);
        var target = Path.Combine(paths.InstallFolder, name);
        if (Directory.Exists(source))
        {
            Retry(() => Directory.CreateDirectory(target));
            foreach (var entry in Directory.GetFileSystemEntries(source))
            {
                Copy(staging, Path.Combine(name, Path.GetFileName(entry)));
            }

            return;
        }

        CopyFile(source, target, name);
    }

    /// <summary>
    /// First into the folder of the updater, then by a rename to its final place: a power cut in between leaves no program file that is
    /// only half there.
    /// </summary>
    private void CopyProgram(string staging)
    {
        const string name = UpdateProduct.ExecutableName;
        var unfinished = Path.Combine(paths.FailedFolder, UnfinishedProgramName);
        Retry(() => Directory.CreateDirectory(paths.FailedFolder));
        CopyFile(Path.Combine(staging, name), unfinished, name);
        Retry(() => File.Move(unfinished, Path.Combine(paths.InstallFolder, name)));
    }

    private void CopyFile(string source, string target, string name) =>
        Retry(() =>
        {
            BeforeCopyFile?.Invoke(name);

            // Overwriting, because a failed attempt can leave half a file.
            File.Copy(source, target, overwrite: true);

            // Windows writes the content to the disk later. Without this, the marker could be gone for good while a power cut still
            // takes the content of the new files with it.
            using var written = new FileStream(target, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            written.Flush(flushToDisk: true);
        });

    private void Retry(Action action) => FileRetry.Run(action, attempts, retryDelay);
}
