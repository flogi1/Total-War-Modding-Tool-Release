using System.Text.Json;
using TotalWarModTool.Storage;

namespace TotalWarModTool.Session;

/// <summary>
/// One folder below the recovery root whose owner.lock this object holds. Each running instance of the app has one; a folder whose lock
/// can be taken belongs to an instance that is gone. A backup is <c>&lt;id&gt;.json</c>, its mark the empty file <c>&lt;id&gt;.restoring</c>.
/// </summary>
public sealed class RecoveryFolder : IDisposable
{
    public const int SchemaVersion = 1;

    private const string LockName = "owner.lock";
    private const string BackupExtension = ".json";
    private const string MarkExtension = ".restoring";
    private const string BadExtension = ".bad";
    private const int CreateAttempts = 3;

    private readonly string _root;
    private readonly string _path;
    private readonly object _gate = new();
    private FileStream? _lock;

    private RecoveryFolder(string root, string path, FileStream ownerLock)
    {
        _root = root;
        _path = path;
        _lock = ownerLock;
    }

    private bool Released
    {
        get
        {
            lock (_gate)
            {
                return _lock is null;
            }
        }
    }

    /// <summary>A new folder with a new name. IOException or UnauthorizedAccessException when that is not possible.</summary>
    public static RecoveryFolder Create(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        for (var attempt = 1; ; attempt++)
        {
            var path = Path.Combine(root, Guid.NewGuid().ToString());
            try
            {
                Directory.CreateDirectory(path);
                return new RecoveryFolder(root, path, TakeLock(path));
            }
            catch (IOException) when (attempt < CreateAttempts)
            {
                // Another instance that looks for orphans took (or removed) the new folder in this very moment: another name.
            }
        }
    }

    /// <summary>
    /// Takes every folder below the root that no running instance holds. Empty ones are removed. Only folders named by a GUID count,
    /// links do not. Never throws for the file system: what cannot be looked at is left.
    /// </summary>
    public static IReadOnlyList<RecoveryFolder> ClaimOrphans(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var claimed = new List<RecoveryFolder>();
        DirectoryInfo[] folders;
        try
        {
            var directory = new DirectoryInfo(root);
            if (!directory.Exists)
            {
                return claimed;
            }

            folders = directory.GetDirectories();
        }
        catch (Exception ex) when (IsFileSystem(ex))
        {
            return claimed;
        }

        foreach (var folder in folders)
        {
            if (!Guid.TryParse(folder.Name, out _))
            {
                continue;
            }

            try
            {
                if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    continue;
                }

                var orphan = new RecoveryFolder(root, folder.FullName, TakeLock(folder.FullName));
                orphan.RemoveLeftovers();
                if (!orphan.RemoveIfEmpty())
                {
                    claimed.Add(orphan);
                }
            }
            catch (Exception ex) when (IsFileSystem(ex))
            {
                // In use, or it cannot be looked at: left for the next start.
            }
        }

        return claimed;
    }

    /// <summary>
    /// The backups of the folder. A broken one is copied to <c>&lt;root&gt;\&lt;id&gt;.json.bad</c> and removed; one of a newer version stays
    /// and is reported; one that cannot be opened right now stays and is in neither list. Leftovers of a write are removed.
    /// </summary>
    public RecoveryContent Read()
    {
        var entries = new List<RecoveryEntry>();
        var problems = new List<RecoveryProblem>();
        if (Released)
        {
            return new RecoveryContent(entries, problems);
        }

        RemoveLeftovers();
        foreach (var file in Files())
        {
            var name = Path.GetFileName(file);
            if (!name.EndsWith(BackupExtension, StringComparison.OrdinalIgnoreCase)
                || !Guid.TryParse(name[..^BackupExtension.Length], out var id))
            {
                continue;
            }

            var result = JsonFileStore.Load(file, SchemaVersion, () => new EntryFile());
            var game = AsText(result.Value.GameId);
            switch (result.Status)
            {
                case LoadStatus.NewerVersion:
                    // Its fields are not looked at: a newer version may write them in another shape.
                    problems.Add(new RecoveryProblem(id, game, RecoveryProblemKind.NewerVersion, file));
                    break;
                case LoadStatus.Loaded when ToEntry(id, result.Value) is { } entry:
                    entries.Add(entry);
                    break;
                case LoadStatus.Loaded:
                case LoadStatus.Corrupt:
                    problems.Add(new RecoveryProblem(id, game, RecoveryProblemKind.Broken, Quarantine(id, file)));
                    break;
            }
        }

        return new RecoveryContent(entries, problems);
    }

    /// <summary>Writes the backup of the entry, atomically. Throws what the file system throws.</summary>
    public void Write(RecoveryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var body = new EntryBody(entry.GameId, entry.SavedAt, entry.File, entry.Object is { } state
            ? new ObjectBody(ObjectTabFile.From(state.Tab), state.Text, state.BaselineText, state.ProjectId, state.ProjectName)
            : null);
        JsonFileStore.Save(BackupPath(entry.Id), SchemaVersion, body);
    }

    /// <summary>Removes the backup and its mark; true when nothing is left (also when the folder is released or gone).</summary>
    public bool Delete(Guid id)
    {
        if (Released)
        {
            return true;
        }

        var backup = TryDelete(BackupPath(id));
        var mark = TryDelete(MarkPath(id));
        return backup && mark;
    }

    /// <summary>Notes that the backup is being restored. Throws what the file system throws.</summary>
    public void Mark(Guid id)
    {
        ObjectDisposedException.ThrowIf(Released, this);
        File.WriteAllBytes(MarkPath(id), []);
    }

    /// <summary>Removes the mark only. Throws what the file system throws; a released or removed folder has nothing to remove.</summary>
    public void Unmark(Guid id)
    {
        if (Released)
        {
            return;
        }

        try
        {
            File.Delete(MarkPath(id));
        }
        catch (DirectoryNotFoundException)
        {
            // no folder, no mark
        }
    }

    public bool IsMarked(Guid id) => !Released && File.Exists(MarkPath(id));

    /// <summary>True when the folder and its lock are gone; false while anything else is in it.</summary>
    public bool RemoveIfEmpty()
    {
        lock (_gate)
        {
            if (_lock is null)
            {
                return !Directory.Exists(_path);
            }

            try
            {
                if (Directory.EnumerateFileSystemEntries(_path)
                    .Any(entry => !string.Equals(Path.GetFileName(entry), LockName, StringComparison.OrdinalIgnoreCase)))
                {
                    return false;
                }

                _lock.Dispose();
                _lock = null;
                File.Delete(Path.Combine(_path, LockName));
                Directory.Delete(_path);
                return true;
            }
            catch (Exception ex) when (IsFileSystem(ex))
            {
                return !Directory.Exists(_path);
            }
        }
    }

    /// <summary>Removes every backup and the folder; false when something could not be removed.</summary>
    public bool DeleteAll()
    {
        if (!Released)
        {
            foreach (var file in Files())
            {
                if (!string.Equals(Path.GetFileName(file), LockName, StringComparison.OrdinalIgnoreCase))
                {
                    TryDelete(file);
                }
            }
        }

        return RemoveIfEmpty();
    }

    /// <summary>Releases the lock, deletes nothing.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _lock?.Dispose();
            _lock = null;
        }
    }

    /// <summary>
    /// Removes the backup of a write that finished after <see cref="DeleteAll"/>, also after the lock was released: such a write created
    /// the folder again.
    /// </summary>
    internal void Discard(Guid id)
    {
        TryDelete(BackupPath(id));
        TryDelete(MarkPath(id));
        try
        {
            var lockFile = Path.Combine(_path, LockName);
            if (Released && Directory.Exists(_path) && !File.Exists(lockFile) && !Directory.EnumerateFileSystemEntries(_path).Any())
            {
                Directory.Delete(_path);
            }
            else
            {
                RemoveIfEmpty();
            }
        }
        catch (Exception ex) when (IsFileSystem(ex))
        {
            // An empty folder that stays is removed by the next start.
        }
    }

    private static FileStream TakeLock(string folder) =>
        new(Path.Combine(folder, LockName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    private static bool IsFileSystem(Exception ex) => ex is IOException or UnauthorizedAccessException;

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception ex) when (IsFileSystem(ex))
        {
            return false;
        }
    }

    private static string? AsText(JsonElement? element) =>
        element is { ValueKind: JsonValueKind.String } text ? text.GetString() : null;

    private static RecoveryEntry? ToEntry(Guid id, EntryFile file)
    {
        if (AsText(file.GameId) is not { Length: > 0 } game
            || file.SavedAt is not { ValueKind: JsonValueKind.String } savedAt || !savedAt.TryGetDateTimeOffset(out var time))
        {
            return null;
        }

        // Exactly one of the two parts; JSON null and a missing property both read as absent.
        return (file.File, file.Object) switch
        {
            ({ } body, null) when ToFileState(body) is { } state => new RecoveryEntry(id, game, time, state),
            (null, { } body) when ToObjectState(body) is { } state => new RecoveryEntry(id, game, time, null, state),
            _ => null,
        };
    }

    private static RecoveryFileState? ToFileState(JsonElement body)
    {
        if (!JsonFileStore.TryDeserialize<RecoveryFileState>(body, out var state))
        {
            return null;
        }

        var usable = state.ProjectId != Guid.Empty
            && !string.IsNullOrWhiteSpace(state.RelativeFile)
            && !Path.IsPathRooted(state.RelativeFile)
            && !state.RelativeFile.Split('\\', '/').Contains("..")
            && state.Text is not null;
        return usable ? state : null;
    }

    private static RecoveryObjectState? ToObjectState(JsonElement body) =>
        JsonFileStore.TryDeserialize<ObjectBodyFile>(body, out var state)
        && state.Tab?.Repair() is { } tab
        && state.Text is { Length: > 0 } text
        && state.BaselineText is { } baseline
        && state.ProjectId != Guid.Empty
            ? new RecoveryObjectState(tab, text, baseline, state.ProjectId, state.ProjectName)
            : null;

    // Copied to the root, outside the folders of the instances, so that the folder can become empty and the file is reported only once.
    private string Quarantine(Guid id, string file)
    {
        var bad = Path.Combine(_root, id + BackupExtension + BadExtension);
        try
        {
            File.Copy(file, bad, overwrite: true);
        }
        catch (Exception ex) when (IsFileSystem(ex))
        {
            return file;   // the only copy stays where it is
        }

        TryDelete(file + BadExtension);   // the copy JsonFileStore made inside the folder
        TryDelete(file);
        TryDelete(MarkPath(id));
        return bad;
    }

    // Temp files of a write that did not finish, marks without a backup and inner .bad copies whose original is gone.
    private void RemoveLeftovers()
    {
        foreach (var file in Files())
        {
            var leftover = file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                || (file.EndsWith(MarkExtension, StringComparison.OrdinalIgnoreCase)
                    && !File.Exists(file[..^MarkExtension.Length] + BackupExtension))
                || (file.EndsWith(BadExtension, StringComparison.OrdinalIgnoreCase) && !File.Exists(file[..^BadExtension.Length]));
            if (leftover)
            {
                TryDelete(file);
            }
        }
    }

    private string[] Files()
    {
        try
        {
            return Directory.GetFiles(_path);
        }
        catch (Exception ex) when (IsFileSystem(ex))
        {
            return [];
        }
    }

    private string BackupPath(Guid id) => Path.Combine(_path, id + BackupExtension);

    private string MarkPath(Guid id) => Path.Combine(_path, id + MarkExtension);

    // The stored body; schemaVersion is added by JsonFileStore, the id is the file name.
    private sealed record EntryBody(string GameId, DateTimeOffset SavedAt, RecoveryFileState? File, ObjectBody? Object);

    private sealed record ObjectBody(ObjectTabFile Tab, string Text, string BaselineText, Guid? ProjectId, string? ProjectName);

    // Read leniently: the version is looked at before the shape of any field matters.
    private sealed class EntryFile
    {
        public JsonElement? GameId { get; set; }
        public JsonElement? SavedAt { get; set; }
        public JsonElement? File { get; set; }
        public JsonElement? Object { get; set; }
    }

    private sealed class ObjectBodyFile
    {
        public ObjectTabFile? Tab { get; set; }
        public string? Text { get; set; }
        public string? BaselineText { get; set; }
        public Guid? ProjectId { get; set; }
        public string? ProjectName { get; set; }
    }
}
