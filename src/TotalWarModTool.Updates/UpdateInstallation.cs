namespace TotalWarModTool.Updates;

/// <summary>Why this installation cannot update itself.</summary>
public enum InstallProblem { None, NoInstallList, Elevated, NotWritable, IncompleteBackup, AlreadyRunning }

/// <summary>What the app asks before it offers a download.</summary>
public static class UpdateInstallation
{
    /// <summary>The first problem in the order of the enum. <paramref name="elevated"/> null asks Windows.</summary>
    public static InstallProblem Check(UpdatePaths paths, bool? elevated = null)
    {
        if (!File.Exists(Path.Combine(paths.InstallFolder, UpdateProduct.InstallListName)))
        {
            return InstallProblem.NoInstallList;
        }

        // The updater starts from a folder that every program of the user can write to; it must not get administrator rights there.
        if (elevated ?? Environment.IsPrivilegedProcess)
        {
            return InstallProblem.Elevated;
        }

        if (!CanWrite(paths.InstallFolder))
        {
            return InstallProblem.NotWritable;
        }

        if (paths.HasIncompleteBackup())
        {
            return InstallProblem.IncompleteBackup;
        }

        // Without the folder nobody holds the lock. If it cannot even be created, the preparation reports that as a file error.
        return Directory.Exists(paths.OwnFolder) && UpdateLock.IsHeld(paths) ? InstallProblem.AlreadyRunning : InstallProblem.None;
    }

    /// <summary>Creates an empty file, which Windows deletes when it is closed: nothing stays, even if the process dies.</summary>
    public static bool CanWrite(string folder)
    {
        try
        {
            var probe = Path.Combine(folder, ".update-write-test-" + Guid.NewGuid().ToString("N"));
            using var file = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
