namespace TotalWarModTool.Updates;

/// <summary>
/// Lock per program folder: only one update operation runs at a time, and the clean-up at startup touches nothing meanwhile.
/// An exclusively opened file instead of a mutex, because the update changes threads while it runs; if the process dies, Windows
/// releases the file by itself.
/// </summary>
public sealed class UpdateLock : IDisposable
{
    private readonly FileStream _file;

    private UpdateLock(FileStream file)
    {
        _file = file;
    }

    /// <summary>Null if somebody else holds it, or if the file cannot be opened (also because its folder cannot be created).</summary>
    public static UpdateLock? TryAcquire(UpdatePaths paths)
    {
        try
        {
            Directory.CreateDirectory(paths.OwnFolder);
            var file = new FileStream(paths.LockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            return new UpdateLock(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static bool IsHeld(UpdatePaths paths)
    {
        using var probe = TryAcquire(paths);
        return probe is null;
    }

    public void Dispose() => _file.Dispose();
}
