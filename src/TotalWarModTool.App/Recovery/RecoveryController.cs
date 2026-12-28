using System.IO;
using TotalWarModTool.Editing;
using TotalWarModTool.Logging;
using TotalWarModTool.Session;

namespace TotalWarModTool.App;

/// <summary>
/// The backup of unsaved tables, loc files and object texts: decides in rounds which tab is written and whose backup is deleted. A save, a
/// reload, an apply, a discard, a move to another object and a closed tab delete at once; an undo or typing back to the baseline only in the
/// next round, so that a redo in between leaves no gap. A text that waits for its build is marked from the start of that build to the next
/// round. Lives on the UI thread; only the writing of the files runs on a pool thread.
/// </summary>
internal sealed class RecoveryController
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    // How long the close of the app waits for a write that is running; it deletes the folder afterwards either way.
    private static readonly TimeSpan EndWait = TimeSpan.FromSeconds(5);

    private readonly DocumentsController _documents;
    private readonly ObjectsController? _objects;
    private readonly ProjectsController _projects;
    private readonly RecoveryWriter _writer;
    private readonly string _gameId;
    private readonly Func<bool> _paused;
    private readonly TimeProvider _time;
    private readonly IAppLog _log;
    private readonly Dictionary<TabViewModel, TabBackup> _backups = [];
    private readonly List<(RecoveryFolder Folder, Guid Id)> _undeleted = [];   // adopted backups whose delete failed
    private Task? _writing;
    private bool _running;
    private volatile bool _ended;
    private bool _reported;
    private bool _roundFailed;                  // a round as a whole, until one goes through; a failed write is noted at its tab
    private volatile bool _working = true;      // kept, not computed on demand: the collections belong to the UI thread

    public RecoveryController(DocumentsController documents, ObjectsController? objects, ProjectsController projects, RecoveryWriter writer,
        string gameId, Func<bool> paused, TimeProvider time, IAppLog log)
    {
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
        ArgumentNullException.ThrowIfNull(paused);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(log);

        _documents = documents;
        _objects = objects;
        _projects = projects;
        _writer = writer;
        _gameId = gameId;
        _paused = paused;
        _time = time;
        _log = log;
        documents.ChangesSettled += OnChangesSettled;
        if (objects is not null)
        {
            objects.BuildStarting += OnBuildStarting;
            objects.TextSettled += OnTextSettled;
        }
    }

    /// <summary>A backup could not be written. Raised at most once.</summary>
    public event EventHandler? Failed;

    /// <summary>Writes what changed since the last round and deletes what is not modified any more. Never throws.</summary>
    public async Task RunRoundAsync()
    {
        if (_running || _ended || _paused())
        {
            return;
        }

        _running = true;
        var through = false;
        try
        {
            await RoundAsync();
            through = true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Report("The backup of unsaved changes failed.", exception);
        }
        finally
        {
            _roundFailed = !through;
            _running = false;
            UpdateWorking();
        }
    }

    /// <summary>
    /// Not ended, the last round went through, and no tab has changes that are missing on disk because their write failed. From any thread.
    /// </summary>
    public bool IsWorking => !_ended && _working;

    /// <summary>The tab was restored from this backup: it goes when the tab has a backup of its own, or its changes are saved or given up.</summary>
    public void Adopt(TabViewModel tab, RecoveryFolder folder, Guid id)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(folder);
        if (tab is not (EditableRowsTabViewModel or ObjectTabViewModel))
        {
            throw new ArgumentException("Only a table, a loc file or an object tab has a backup.", nameof(tab));
        }

        var backup = BackupOf(tab);
        DeleteAdopted(backup);
        backup.Adopted = (folder, id);
        backup.Written = null;                      // the next round writes, also the same state, and then deletes the adopted one
    }

    /// <summary>The close of the main window was accepted: nothing is written any more, and the backups of the open tabs go.</summary>
    public void End()
    {
        if (_ended)
        {
            return;
        }

        _ended = true;
        _writing?.Wait(EndWait);                    // only the part on the pool thread: the rest of the round needs this thread
        if (!_writer.DeleteAll())
        {
            _log.Warn("The backups of this run could not all be deleted.");
        }

        foreach (var backup in _backups.Values)
        {
            DeleteAdopted(backup);
        }

        RetryAdopted();
    }

    private async Task RoundAsync()
    {
        _writer.RetryDeletes();
        RetryAdopted();

        var jobs = new List<Job>();
        CollectTables(jobs);
        CollectObjects(jobs);
        if (jobs.Count == 0)
        {
            return;
        }

        var writing = Task.Run(() => jobs.ConvertAll(Write));
        _writing = writing;
        var results = await writing;
        if (_ended)
        {
            return;
        }

        foreach (var (job, written, failure) in results)
        {
            if (failure is not null)
            {
                // Saved or given up meanwhile: nothing of the tab is missing.
                job.Backup.WriteFailed |= job.Backup.Settled == job.Settled;
                Report($"The unsaved changes of \"{DisplayText.Safe(job.Name)}\" could not be backed up.", failure);
                continue;
            }

            if (written)
            {
                job.Backup.WriteFailed = false;
            }

            // Not written: deleted meanwhile. Settled meanwhile: the same state may come back with an undo and must be written then.
            // Adopted meanwhile: what was written does not hold that backup, so the next round writes again and deletes it then.
            if (!written || job.Backup.Settled != job.Settled || job.Backup.Adopted != job.Adopted)
            {
                continue;
            }

            job.Backup.Written = job.State;
            DeleteAdopted(job.Backup);              // only now: the own backup holds the changes
        }
    }

    private void CollectTables(List<Job> jobs)
    {
        foreach (var tab in _documents.EditableTabs)
        {
            if (!tab.IsModified)
            {
                DeleteOf(tab);
                continue;
            }

            var document = tab.Document;
            Add(jobs, tab, document.StateToken, tab.RelativeFile, () =>
            {
                var projectId = tab.ProjectId;
                var relativeFile = tab.RelativeFile;
                var based = _documents.KnownFingerprint(tab);
                var snapshot = document.TakeSnapshot();
                return id =>
                {
                    var text = snapshot.ToText();
                    if (text.Text is null)
                    {
                        throw new InvalidDataException("The text cannot be written: " + text.Detail);
                    }

                    return new RecoveryEntry(id, _gameId, _time.GetUtcNow(),
                        new RecoveryFileState(projectId, relativeFile, based?.Length, based?.ContentHash, text.Text));
                };
            });
        }
    }

    private void CollectObjects(List<Job> jobs)
    {
        if (_objects is null)
        {
            return;
        }

        var active = _projects.Active;              // also one that cannot be used right now: "none" would end the question at the restore
        foreach (var tab in _objects.ObjectTabs)
        {
            // While it builds, the tab shows the text of the old result (or none): what is on disk stays, and so does the mark.
            if (tab.State == ObjectTabState.Building)
            {
                continue;
            }

            if (_backups.TryGetValue(tab, out var backup))
            {
                Unmark(backup);                     // the build is over and the text has been shown since the last round
            }

            if (!tab.IsModified)
            {
                DeleteOf(tab);
                continue;
            }

            // An emptied text cannot be stored (it would read as a broken backup): the last one stays.
            if (tab.Text.Length == 0)
            {
                continue;
            }

            // A restored text keeps where it comes from until that is settled; before the first build nothing else is known.
            var state = tab.RestoredBase is { } restored
                ? new ObjectState(tab.Text, restored.BaselineText, restored.ProjectId, restored.ProjectName)
                : new ObjectState(tab.Text, tab.BaselineText, active?.Id, active?.DisplayName);
            Add(jobs, tab, state, tab.Current.DisplayKey, () =>
            {
                var history = ObjectHistory.Capture(tab);
                return id => new RecoveryEntry(id, _gameId, _time.GetUtcNow(), null,
                    new RecoveryObjectState(history, state.Text, state.BaselineText, state.ProjectId, state.ProjectName));
            });
        }
    }

    // A job for the tab unless its state is on disk already. capture runs here, on the UI thread, and takes what the pool thread needs.
    private void Add(List<Job> jobs, TabViewModel tab, object state, string name, Func<Func<Guid, RecoveryEntry>> capture)
    {
        var backup = BackupOf(tab);
        if (Equals(backup.Written, state))
        {
            backup.WriteFailed = false;             // back at the state on disk
            return;
        }

        jobs.Add(new Job(backup, state, backup.Settled, _writer.Begin(backup.Id), name, capture(), backup.Adopted));
    }

    // On the pool thread. A tab that fails does not stop the others.
    private (Job Job, bool Written, Exception? Failure) Write(Job job)
    {
        try
        {
            return (job, _writer.Write(job.Ticket, job.Build(job.Ticket.Id)), null);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return (job, false, exception);
        }
    }

    private void OnChangesSettled(object? sender, EditableRowsTabViewModel tab) => Settle(tab, _documents.EditableTabs.Contains(tab));

    private void OnTextSettled(object? sender, ObjectTabViewModel tab) => Settle(tab, _objects!.ObjectTabs.Contains(tab));

    // What was unsaved is saved or given up: both backups go at once. A tab that is gone is forgotten.
    private void Settle(TabViewModel tab, bool isOpen)
    {
        if (!_backups.TryGetValue(tab, out var backup))
        {
            return;
        }

        backup.Settled++;
        Delete(backup);
        if (!isOpen)
        {
            _backups.Remove(tab);
        }

        UpdateWorking();
    }

    // A tab that went without a word has nothing to miss either.
    private void UpdateWorking() =>
        _working = !_roundFailed && !_backups.Any(pair => pair.Value.WriteFailed && IsOpen(pair.Key));

    private bool IsOpen(TabViewModel tab) => tab is ObjectTabViewModel shown
        ? _objects!.ObjectTabs.Contains(shown)
        : _documents.EditableTabs.Contains((EditableRowsTabViewModel)tab);

    // The build of a waiting text may bring the app down: marked, the next start asks before it restores the text again. The own backup is
    // marked also before it is written, and the adopted one while it is still the only one.
    private void OnBuildStarting(object? sender, ObjectTabViewModel tab)
    {
        if (_ended || !tab.IsTextWaiting)
        {
            return;
        }

        var backup = BackupOf(tab);
        backup.OwnMarked = true;                    // also when it throws: the writer sets the mark with its next write then
        TryMarkFile(() => _writer.Mark(backup.Id), "A backup could not be marked.");
        if (backup.Adopted is { } adopted)
        {
            backup.AdoptedMarked = true;
            TryMarkFile(() => adopted.Folder.Mark(adopted.Id), "An adopted backup could not be marked.");
        }
    }

    // Only what was marked here. A mark that cannot be removed now is tried again by the next round.
    private void Unmark(TabBackup backup)
    {
        if (backup.OwnMarked)
        {
            backup.OwnMarked = !TryMarkFile(() => _writer.Unmark(backup.Id), "The mark of a backup could not be removed.");
        }

        if (backup.AdoptedMarked && backup.Adopted is { } adopted)
        {
            backup.AdoptedMarked = !TryMarkFile(() => adopted.Folder.Unmark(adopted.Id), "The mark of an adopted backup could not be removed.");
        }
    }

    // A mark is a precaution: a failure is logged and neither stops the build nor counts as a failed backup.
    private bool TryMarkFile(Action change, string failure)
    {
        try
        {
            change();
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            _log.Error(failure, exception);
            return false;
        }
    }

    private void DeleteOf(TabViewModel tab)
    {
        if (_backups.TryGetValue(tab, out var backup))
        {
            Delete(backup);
        }
    }

    // Both backups of the tab (their marks go with them), and the written state is forgotten: the same state may be there again.
    private void Delete(TabBackup backup)
    {
        _writer.Delete(backup.Id);
        backup.OwnMarked = false;
        backup.Written = null;
        backup.WriteFailed = false;
        DeleteAdopted(backup);
    }

    private void DeleteAdopted(TabBackup backup)
    {
        if (backup.Adopted is not { } adopted)
        {
            return;
        }

        backup.Adopted = null;
        backup.AdoptedMarked = false;
        if (!TryDelete(adopted))
        {
            _undeleted.Add(adopted);
        }
    }

    private void RetryAdopted() => _undeleted.RemoveAll(TryDelete);

    private static bool TryDelete((RecoveryFolder Folder, Guid Id) adopted)
    {
        if (!adopted.Folder.Delete(adopted.Id))
        {
            return false;
        }

        adopted.Folder.RemoveIfEmpty();
        return true;
    }

    private TabBackup BackupOf(TabViewModel tab)
    {
        if (!_backups.TryGetValue(tab, out var backup))
        {
            _backups.Add(tab, backup = new TabBackup());
        }

        return backup;
    }

    private void Report(string message, Exception exception)
    {
        _log.Error(message, exception);
        if (!_reported)
        {
            _reported = true;
            Failed?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class TabBackup
    {
        public Guid Id { get; } = Guid.NewGuid();
        public object? Written { get; set; }        // the state on disk: the StateToken of a document, or an ObjectState
        public bool WriteFailed { get; set; }       // the last write failed and nothing has made up for it
        public int Settled { get; set; }
        public (RecoveryFolder Folder, Guid Id)? Adopted { get; set; }
        public bool OwnMarked { get; set; }
        public bool AdoptedMarked { get; set; }
    }

    // What the backup of an object tab depends on. History and position are not in it: they change only with a move to another object, which
    // TextSettled reports.
    private sealed record ObjectState(string Text, string BaselineText, Guid? ProjectId, string? ProjectName);

    private sealed record Job(TabBackup Backup, object State, int Settled, RecoveryTicket Ticket, string Name, Func<Guid, RecoveryEntry> Build,
        (RecoveryFolder Folder, Guid Id)? Adopted);
}
