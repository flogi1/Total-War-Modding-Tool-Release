using TotalWarModTool.Logging;

namespace TotalWarModTool.Updates;

/// <summary>
/// Removes a folder with a copy of the program that nothing needs any more: a backup, a failed version, a former staging folder.
/// Somebody may still work in a program that runs from it. The program file goes first, because Windows refuses to delete a running
/// one: then everything else stays too. A recursive delete would remove the other files of the running program and only then fail.
/// Windows also refuses to delete read-only files, although it moves them, so that attribute is cleared on the way.
/// </summary>
internal static class RetiredFolder
{
    /// <summary>Does nothing if the folder does not exist. Throws if it, or a part of it, stays.</summary>
    public static void Delete(string folder, int attempts = 10, TimeSpan? pause = null)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        DeleteProgram(Path.Combine(folder, UpdateProduct.ExecutableName), attempts, pause);
        FileRetry.Run(() =>
        {
            // A failed attempt may have removed it after all.
            if (Directory.Exists(folder))
            {
                ClearReadOnly(new DirectoryInfo(folder));
                Directory.Delete(folder, recursive: true);
            }
        }, attempts, pause);
    }

    /// <summary>If the file stays, it is as it was, including its attributes.</summary>
    private static void DeleteProgram(string file, int attempts, TimeSpan? pause)
    {
        if (!File.Exists(file))
        {
            return;
        }

        var attributes = File.GetAttributes(file);
        try
        {
            FileRetry.Run(() =>
            {
                ClearReadOnly(new FileInfo(file));
                File.Delete(file);
            }, attempts, pause);
        }
        catch when (attributes.HasFlag(FileAttributes.ReadOnly))
        {
            File.SetAttributes(file, attributes);
            throw;
        }
    }

    /// <summary>For a file, or a folder with everything in it. A link is treated itself, not what it points to.</summary>
    private static void ClearReadOnly(FileSystemInfo entry)
    {
        if (entry.Attributes.HasFlag(FileAttributes.ReadOnly))
        {
            entry.Attributes &= ~FileAttributes.ReadOnly;
        }

        if (entry is DirectoryInfo { LinkTarget: null } folder)
        {
            foreach (var inner in folder.EnumerateFileSystemInfos())
            {
                ClearReadOnly(inner);
            }
        }
    }

    /// <summary>
    /// For folders that a later run removes just as well. False if it, or a part of it, stays. Never throws: after a swap or a rollback
    /// the program is complete, and an exception would make it look like a failure.
    /// </summary>
    public static bool TryDelete(string folder, IAppLog log, int attempts = 1, TimeSpan? pause = null)
    {
        try
        {
            Delete(folder, attempts, pause);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Info($"{folder} stays for now: {ex.Message}");
            return false;
        }
        catch (Exception ex)
        {
            log.Error($"{folder} stays for now, unexpected error.", ex);
            return false;
        }
    }
}
