namespace TotalWarModTool.Session;

/// <summary>What <see cref="RecoveryWriter.Begin"/> hands out before a write: a delete of the same id after it makes the write void.</summary>
public readonly record struct RecoveryTicket(Guid Id, int Generation);

/// <summary>
/// The backups of this instance. One <see cref="Write"/> at a time, on a pool thread; everything else from any thread. None of that waits
/// for the writing of a backup: <see cref="Mark"/>, <see cref="Unmark"/>, <see cref="Delete"/> and <see cref="DeleteAll"/> can wait for one
/// another's file operations and for the moment in which a write sets or removes its mark file. The folder is created by the first write.
/// </summary>
public sealed class RecoveryWriter : IDisposable
{
    private readonly string _root;
    private readonly Action? _beforeWrite;
    private readonly Action? _afterWrite;

    // Keeps the mark files in step with _marked: held while the set is changed or read and a mark file follows it, never while a backup
    // is written. Taken before _gate, never while _gate is held.
    private readonly object _markGate = new();

    // Guards the fields below for short moments only; no file is touched while it is held.
    private readonly object _gate = new();
    private readonly Dictionary<Guid, int> _generations = [];
    private readonly HashSet<Guid> _failedDeletes = [];
    private readonly HashSet<Guid> _marked = [];
    private RecoveryFolder? _folder;
    private bool _deletedAll;
    private bool _disposed;

    /// <summary>Creates nothing yet.</summary>
    public RecoveryWriter(string root)
        : this(root, null, null)
    {
    }

    /// <summary>With hooks around the writing of the file, for tests of what happens meanwhile.</summary>
    internal RecoveryWriter(string root, Action? beforeWrite, Action? afterWrite)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        _root = root;
        _beforeWrite = beforeWrite;
        _afterWrite = afterWrite;
    }

    public RecoveryTicket Begin(Guid id)
    {
        lock (_gate)
        {
            return new RecoveryTicket(id, _generations.GetValueOrDefault(id));
        }
    }

    /// <summary>
    /// Writes the backup. False when it was deleted meanwhile (then nothing is left of it) or the writer takes no more writes. Throws what
    /// the file system throws; the previous backup stays then. Of the mark only one that is wanted, missing and cannot be created throws: one
    /// that cannot be removed stays until the next write, an <see cref="Unmark"/> or the end.
    /// </summary>
    public bool Write(RecoveryTicket ticket, RecoveryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (IsStale(ticket))
        {
            return false;
        }

        var folder = Folder();
        if (folder is null)
        {
            return false;
        }

        _beforeWrite?.Invoke();
        if (IsStale(ticket))
        {
            return false;
        }

        try
        {
            FollowMark(folder, ticket.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException && IsStale(ticket))
        {
            return false;   // DeleteAll or Dispose took the folder away in this very moment
        }

        folder.Write(entry);
        _afterWrite?.Invoke();

        bool stale, deletedAll;
        lock (_gate)
        {
            deletedAll = _deletedAll;
            stale = deletedAll || _generations.GetValueOrDefault(ticket.Id) != ticket.Generation;
            if (!stale)
            {
                _failedDeletes.Remove(ticket.Id);   // or a repeat of that delete would take the fresh backup
            }
        }

        if (!stale)
        {
            return true;
        }

        if (deletedAll)
        {
            folder.Discard(ticket.Id);
        }
        else if (!folder.Delete(ticket.Id))
        {
            Remember(ticket.Id);
        }

        return false;
    }

    public void Delete(Guid id)
    {
        RecoveryFolder? folder;
        int generation;
        bool deleted;
        lock (_markGate)
        {
            lock (_gate)
            {
                // First: a write that is running sees the new generation after it, whatever the delete below finds.
                generation = _generations.GetValueOrDefault(id) + 1;
                _generations[id] = generation;
                _marked.Remove(id);
                folder = _folder;
            }

            deleted = folder is null || folder.Delete(id);
        }

        if (!deleted)
        {
            lock (_gate)
            {
                if (_generations[id] == generation)
                {
                    _failedDeletes.Add(id);
                }
            }
        }
    }

    /// <summary>
    /// Marks the backup of the id, also before or during its first write: that write sets the mark before the file. Throws what the file
    /// system throws; the next write sets the mark then.
    /// </summary>
    public void Mark(Guid id)
    {
        lock (_markGate)
        {
            RecoveryFolder? folder;
            lock (_gate)
            {
                if (_deletedAll || _disposed)
                {
                    return;
                }

                _marked.Add(id);
                folder = _folder;
            }

            folder?.Mark(id);
        }
    }

    /// <summary>Removes the mark. Throws what the file system throws; the id counts as marked then.</summary>
    public void Unmark(Guid id)
    {
        lock (_markGate)
        {
            RecoveryFolder? folder;
            lock (_gate)
            {
                if (_deletedAll || _disposed)
                {
                    return;
                }

                folder = _folder;
            }

            folder?.Unmark(id);
            lock (_gate)
            {
                _marked.Remove(id);
            }
        }
    }

    public void RetryDeletes()
    {
        RecoveryFolder? folder;
        Guid[] ids;
        lock (_gate)
        {
            folder = _folder;
            ids = [.. _failedDeletes];
        }

        foreach (var id in ids)
        {
            if (folder is not null && folder.Delete(id))
            {
                lock (_gate)
                {
                    _failedDeletes.Remove(id);
                }
            }
        }
    }

    /// <summary>Removes the folder with everything in it and takes no more writes; false when something could not be removed.</summary>
    public bool DeleteAll()
    {
        RecoveryFolder? folder;
        lock (_markGate)
        {
            lock (_gate)
            {
                _deletedAll = true;
                _failedDeletes.Clear();
                _marked.Clear();
                folder = _folder;
            }
        }

        return folder?.DeleteAll() ?? true;
    }

    /// <summary>Releases the folder, deletes nothing.</summary>
    public void Dispose()
    {
        RecoveryFolder? folder;
        lock (_gate)
        {
            _disposed = true;
            folder = _folder;
        }

        folder?.Dispose();
    }

    private bool IsStale(RecoveryTicket ticket)
    {
        lock (_gate)
        {
            return _deletedAll || _disposed || _generations.GetValueOrDefault(ticket.Id) != ticket.Generation;
        }
    }

    // Creates or removes the mark file of the id, whichever is wanted now. A mark that is there is not written again, and one that cannot be
    // removed stays: a held mark file (a virus scanner) must not cost the backup.
    private void FollowMark(RecoveryFolder folder, Guid id)
    {
        lock (_markGate)
        {
            bool marked;
            lock (_gate)
            {
                marked = _marked.Contains(id);
            }

            if (!marked)
            {
                try
                {
                    folder.Unmark(id);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The next write tries again. Nobody else has to: after a delete that failed on a held mark the caller does not call
                    // Unmark. So the mark can stay until the next write or the end, and costs at most one question after a crash.
                }
            }
            else if (!folder.IsMarked(id))
            {
                folder.Mark(id);
            }
        }
    }

    private void Remember(Guid id)
    {
        lock (_gate)
        {
            _failedDeletes.Add(id);
        }
    }

    // Creating runs without the lock; there is only one write at a time.
    private RecoveryFolder? Folder()
    {
        lock (_gate)
        {
            if (_folder is not null)
            {
                return _folder;
            }
        }

        var created = RecoveryFolder.Create(_root);
        lock (_gate)
        {
            if (!_deletedAll && !_disposed)
            {
                return _folder = created;
            }
        }

        created.RemoveIfEmpty();
        return null;
    }
}
