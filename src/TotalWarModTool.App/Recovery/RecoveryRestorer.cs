using System.IO;
using TotalWarModTool.Editing;
using TotalWarModTool.Logging;
using TotalWarModTool.Operations;
using TotalWarModTool.PackFiles;
using TotalWarModTool.Projects;
using TotalWarModTool.Session;
using TotalWarModTool.Tables;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App;

/// <summary>
/// Brings the backups that earlier instances left behind back into tabs: claims their folders, waits until the app is ready, asks where
/// something could be overwritten and puts the rows in as one step that undo takes back. The texts of object tabs go to
/// <see cref="ObjectTextRestorer"/>, before the files, or after them while no object can be built. Lives on the UI thread; files are read on
/// pool threads, so the tabs may change while it waits, and it looks again directly before it puts anything in.
/// </summary>
internal sealed class RecoveryRestorer : IDisposable
{
    private readonly string _root;
    private readonly string _gameId;
    private readonly WorkspaceController _workspace;
    private readonly ProjectsController _projects;
    private readonly DocumentsController _documents;
    private readonly ObjectsController? _objects;
    private readonly Func<bool> _objectsBusy;
    private readonly RecoveryController _recovery;
    private readonly IOperationRunner _runner;
    private readonly IRecoveryDialogs _dialogs;
    private readonly Func<bool> _sessionSettled;
    private readonly Func<bool> _paused;
    private readonly IAppLog _log;
    private readonly AppTexts _texts;
    private readonly RecoveryGate _gate;
    private readonly ObjectTextRestorer? _objectTexts;

    private readonly List<RecoveryFolder> _folders = [];
    private readonly List<Backup> _backups = [];
    private readonly List<(RecoveryFolder Folder, RecoveryProblem Problem)> _problems = [];
    private Task? _reading;
    private Task<int>? _restoring;
    private Task<int>? _restoringPostponed;
    private int _restoredFiles;

    /// <param name="objects">The object view; null: the backups of object tabs are left where they are.</param>
    /// <param name="objectsBusy">An apply, a question or a close of an object tab is under way.</param>
    /// <param name="pause">What a wait does before it looks again.</param>
    public RecoveryRestorer(string root, string gameId, WorkspaceController workspace, ProjectsController projects,
        DocumentsController documents, ObjectsController? objects, Func<bool> objectsBusy, RecoveryController recovery, IOperationRunner runner,
        IRecoveryDialogs dialogs, Func<bool> sessionSettled, Func<bool> paused, Func<Task> pause, IAppLog log, AppTexts texts)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(objectsBusy);
        ArgumentNullException.ThrowIfNull(recovery);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(sessionSettled);
        ArgumentNullException.ThrowIfNull(paused);
        ArgumentNullException.ThrowIfNull(pause);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(texts);

        _root = root;
        _gameId = gameId;
        _workspace = workspace;
        _projects = projects;
        _documents = documents;
        _objects = objects;
        _objectsBusy = objectsBusy;
        _recovery = recovery;
        _runner = runner;
        _dialogs = dialogs;
        _sessionSettled = sessionSettled;
        _paused = paused;
        _log = log;
        _texts = texts;
        _gate = new RecoveryGate(IsReady, pause);
        _objectTexts = objects is null ? null
            : new ObjectTextRestorer(objects, projects, documents.Tabs, recovery, _gate, dialogs, log);
    }

    /// <summary>Test seam: called on the UI thread after the reads of one backup and before anything is decided.</summary>
    internal Action? AfterRead { get; set; }

    /// <summary>Claims the folders of earlier instances and reads their backups, on a pool thread. Never throws.</summary>
    public Task ReadAsync() => _reading ??= ReadCoreAsync();

    /// <summary>
    /// Waits until it can start and restores; once per run. The number of tabs that got their backup back. Object texts whose objects cannot be
    /// built yet do not hold the files up: they are left for <see cref="RestorePostponedAsync"/>. Never throws.
    /// </summary>
    public Task<int> RestoreAsync() => _restoring ??= RestoreCoreAsync();

    /// <summary>
    /// Goes on after <see cref="RestoreAsync"/> with the object texts that were postponed there, because no object can be built without the
    /// table versions of the game while the files do not need them. Waits until it can; once per run. The number of all tabs that got their
    /// backup back. Never throws.
    /// </summary>
    public Task<int> RestorePostponedAsync() => _restoringPostponed ??= RestorePostponedCoreAsync();

    /// <summary>
    /// The session has added its tabs: they get their texts before the first of them is built. Synchronous, asks nothing, never throws. Does
    /// nothing before the read is done or after <see cref="Dispose"/>. While a close or an apply is decided it does nothing either: the question
    /// covered the tabs as they were, and the texts come later on the way of the others.
    /// </summary>
    public void AttachToSession()
    {
        if (!_objectsBusy() && !_documents.IsClosing)
        {
            _objectTexts?.AttachToSession();
        }
    }

    /// <summary>Stops waiting and releases the folders; deletes nothing.</summary>
    public void Dispose()
    {
        _gate.Close();
        foreach (var folder in _folders)
        {
            folder.Dispose();
        }
    }

    private async Task ReadCoreAsync()
    {
        try
        {
            var root = _root;
            var read = await Task.Run(() =>
            {
                var found = new List<(RecoveryFolder Folder, RecoveryContent? Content, Exception? Failure)>();
                foreach (var folder in RecoveryFolder.ClaimOrphans(root))
                {
                    try
                    {
                        found.Add((folder, folder.Read(), null));
                    }
                    catch (Exception exception) when (exception is not OutOfMemoryException)
                    {
                        found.Add((folder, null, exception));
                    }
                }

                return found;
            });

            var objects = new List<(RecoveryFolder Folder, RecoveryEntry Entry)>();
            foreach (var (folder, content, failure) in read)
            {
                if (failure is not null)
                {
                    _log.Error("A folder with backups of unsaved changes cannot be read and stays.", failure);
                }

                if (_gate.IsClosed || content is null)
                {
                    folder.Dispose();
                    continue;
                }

                var backups = content.Entries.Where(entry => IsThisGame(entry.GameId) && entry.File is not null)
                    .Select(entry => new Backup(folder, entry, entry.File!)).ToList();
                var texts = _objectTexts is null ? [] : content.Entries.Where(entry => IsThisGame(entry.GameId) && entry.Object is not null).ToList();

                // A damaged backup is moved away by the read and would never be told again, so it is shown whatever game it names.
                var problems = content.Problems
                    .Where(problem => problem.Kind == RecoveryProblemKind.Broken || problem.GameId is null || IsThisGame(problem.GameId))
                    .ToList();
                if (backups.Count == 0 && texts.Count == 0 && problems.Count == 0)
                {
                    folder.RemoveIfEmpty();
                    folder.Dispose();
                    continue;
                }

                _folders.Add(folder);
                _backups.AddRange(backups);
                _problems.AddRange(problems.Select(problem => (folder, problem)));
                objects.AddRange(texts.Select(entry => (folder, entry)));
            }

            _objectTexts?.Take(objects);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _log.Error("The backups of unsaved changes cannot be read.", exception);
        }
    }

    private async Task<int> RestoreCoreAsync()
    {
        try
        {
            await ReadAsync();
            if (_objectTexts is { HasWaiting: true } texts)
            {
                await texts.AttachRestAsync();
            }

            var unusable = new List<(RecoveryFolder Folder, Guid Id, string Line)>();
            var newest = new List<Backup>();
            foreach (var group in _backups.GroupBy(backup => (backup.File.ProjectId, backup.File.RelativeFile.ToUpperInvariant())))
            {
                var ordered = group.OrderByDescending(backup => backup.Entry.SavedAt).ToList();
                newest.Add(ordered[0]);
                unusable.AddRange(ordered.Skip(1).Select(backup => Unusable(backup, _texts.RecoveryReasonOlder)));
            }

            foreach (var backup in newest.OrderBy(backup => backup.Entry.SavedAt))
            {
                try
                {
                    var (tab, reason) = await RestoreOneAsync(backup);
                    _restoredFiles += tab ? 1 : 0;
                    if (reason is not null)
                    {
                        unusable.Add(Unusable(backup, reason));
                    }
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    _log.Error($"A backup of \"{DisplayText.Safe(backup.File.RelativeFile)}\" could not be restored and stays.", exception);
                }
            }

            unusable.AddRange(_problems.Where(item => item.Problem.Kind == RecoveryProblemKind.NewerVersion)
                .Select(item => (item.Folder, item.Problem.Id, $"{item.Problem.Path}: {_texts.RecoveryReasonNewerVersion}")));
            await TellAsync(unusable);

            RemoveEmptyFolders();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _log.Error("Restoring the unsaved changes failed; the backups stay.", exception);
        }

        return RestoredTabs;
    }

    private async Task<int> RestorePostponedCoreAsync()
    {
        await RestoreAsync();
        if (_objectTexts is not null)
        {
            await _objectTexts.AttachPostponedAsync();
            RemoveEmptyFolders();
        }

        return RestoredTabs;
    }

    private int RestoredTabs => _restoredFiles + (_objectTexts?.Restored ?? 0);

    // A folder with a backup in it is not empty, so one that is still waiting or in a tab keeps its folder.
    private void RemoveEmptyFolders()
    {
        foreach (var folder in _folders.Where(_ => !_gate.IsClosed))
        {
            folder.RemoveIfEmpty();
        }
    }

    private async Task TellAsync(List<(RecoveryFolder Folder, Guid Id, string Line)> unusable)
    {
        if (unusable.Count > 0
            && await _gate.AskAsync(static () => true, () => _dialogs.AskDropUnusable(unusable.Select(item => item.Line).ToList())) == true)
        {
            foreach (var (folder, id, _) in unusable)
            {
                folder.Delete(id);
            }
        }

        var broken = _problems.Where(item => item.Problem.Kind == RecoveryProblemKind.Broken).Select(item => item.Problem.Path).ToList();
        if (broken.Count > 0)
        {
            await _gate.AskAsync(static () => true, () =>
            {
                _dialogs.ShowBroken(broken);
                return true;
            });
        }
    }

    // True: the tab has the backup now. A reason: the backup cannot be used. Neither: there is nothing (more) to do.
    private async Task<(bool Restored, string? Unusable)> RestoreOneAsync(Backup backup)
    {
        var (folder, entry, file) = backup;
        var interrupted = folder.IsMarked(entry.Id);
        while (true)
        {
            if (!await _gate.WaitAsync())
            {
                return default;
            }

            if (!_gate.IsReady)
            {
                continue;
            }

            if (interrupted)
            {
                if (await AskAsync(RecoveryQuestion.Interrupted, backup, static () => true) is not { } again)
                {
                    continue;                   // closed: the wait above ends it
                }

                if (again != RecoveryAnswer.Use)
                {
                    DropWhenAsked(again, backup);
                    return default;
                }

                interrupted = false;
                continue;
            }

            var project = _projects.Projects.FirstOrDefault(state => state.Id == file.ProjectId);
            if (project is null || !project.IsUsable)
            {
                return (false, _texts.RecoveryReasonProject);
            }

            // ---- the reads ----
            var schema = _workspace.Schema!.Schema!;
            var projectFolder = project.Folder;
            OpenedEntry? saved;
            try
            {
                saved = await Task.Run(() =>
                    Directory.Exists(projectFolder) ? ProjectFileOpener.OpenText(file.RelativeFile, file.Text, schema) : null);
            }
            catch (ArgumentException)
            {
                return (false, _texts.RecoveryReasonFile);
            }

            if (saved is null)
            {
                return (false, _texts.RecoveryReasonProject);
            }

            if (DocumentsController.TryCreateDocument(saved) is not { } savedDocument)
            {
                // A version the schema does not know fails like damaged text, but means something else to the user.
                return (false, saved.Table is not null && TableTsv.Read(file.Text, schema).Problem?.Problem == TsvProblem.VersionNotInSchema
                    ? _texts.RecoveryReasonVersion
                    : _texts.RecoveryReasonText);
            }

            SilentOpen? read = null;
            if (FindTab(file) is null)
            {
                read = await _projects.OpenSilentlyAsync(file.ProjectId, file.RelativeFile);
                if (read.State == FileProbeState.Unknown || read.Entry is { ReadProblem: not EntryProblem.None })
                {
                    return (false, _texts.RecoveryReasonUnreadable);
                }
            }

            // ---- the rows of today, from the open tab or from the file ----
            var tab = FindTab(file);
            var current = tab?.Document ?? (read?.Entry is { } entryRead ? DocumentsController.TryCreateDocument(entryRead) : null);
            if (current is null)
            {
                if (read?.State == FileProbeState.Present)
                {
                    return (false, _texts.RecoveryReasonFile);
                }

                if (read is null)
                {
                    continue;                   // the tab left while the file was read
                }

                var (opened, missingDone) = await RestoreMissingAsync(backup, saved);
                if (!missingDone)
                {
                    continue;
                }

                return (opened, null);
            }

            if (current.Kind != savedDocument.Kind || current.Version != savedDocument.Version || !current.Columns.SequenceEqual(savedDocument.Columns))
            {
                return (false, _texts.RecoveryReasonVersion);
            }

            var token = current.StateToken;
            var today = current.TakeSnapshot();
            var target = savedDocument.TakeSnapshot();
            var copies = savedDocument.Rows.Select(row => (object?[])row.Clone()).ToList();
            var (same, rows) = await Task.Run(() =>
                (string.Equals(today.ToText().Text, target.ToText().Text, StringComparison.Ordinal), current.CheckReplacement(copies)));

            AfterRead?.Invoke();
            if (_gate.IsClosed)
            {
                return default;
            }

            if (tab is null ? FindTab(file) is not null : !IsStill(tab, current, token))
            {
                continue;                       // the tab changed meanwhile
            }

            if (same)
            {
                // A modified tab keeps the backup until it has one of its own.
                if (tab is { IsModified: true })
                {
                    _recovery.Adopt(tab, folder, entry.Id);
                }
                else
                {
                    folder.Delete(entry.Id);
                }

                return default;
            }

            if (tab is null)
            {
                if (!await _gate.WaitAsync())
                {
                    return default;
                }

                if (!_gate.IsReady || !IsListed(project) || FindTab(file) is not null)
                {
                    continue;
                }

                if (!OpenTab(project, read!.Entry!))
                {
                    continue;
                }

                tab = FindTab(file);
                if (tab is null)
                {
                    return (false, _texts.RecoveryReasonFile);
                }

                continue;                       // decided again, with the tab
            }

            // ---- the decision ----
            var pending = tab.HasPendingEdit;
            var question = tab.IsModified || pending ? RecoveryQuestion.TabHasChanges
                : IsBase(tab, file) ? (RecoveryQuestion?)null
                : RecoveryQuestion.BaseChanged;
            if (question is { } asked)
            {
                // No question over a progress window, a crash dialog or a closing app.
                if (await AskAsync(asked, backup, () => IsStill(tab, current, token) && tab.HasPendingEdit == pending) is not { } answer)
                {
                    continue;                   // the tab changed meanwhile, or closed: the wait above ends it
                }

                if (answer != RecoveryAnswer.Use)
                {
                    DropWhenAsked(answer, backup);
                    return default;
                }
            }

            // ---- directly before the rows go in: no await after the checks ----
            if (!await _gate.WaitAsync())
            {
                return default;
            }

            if (!_gate.IsReady || !IsStill(tab, current, token) || tab.HasPendingEdit != pending)
            {
                continue;
            }

            folder.Mark(entry.Id);
            _documents.RestoreRows(tab, rows);
            _recovery.Adopt(tab, folder, entry.Id);
            return (true, null);
        }
    }

    // The file is gone and no tab of it is open: the backup opens as a deleted file. Done is false when it has to be looked at again.
    private async Task<(bool Opened, bool Done)> RestoreMissingAsync(Backup backup, OpenedEntry saved)
    {
        var (folder, entry, file) = backup;
        AfterRead?.Invoke();
        if (await AskAsync(RecoveryQuestion.FileMissing, backup,
                () => _projects.Projects.Any(state => state.Id == file.ProjectId) && FindTab(file) is null) is not { } answer)
        {
            return (false, false);
        }

        if (answer != RecoveryAnswer.Use)
        {
            DropWhenAsked(answer, backup);
            return (false, true);
        }

        if (!await _gate.WaitAsync())
        {
            return (false, true);
        }

        var project = _projects.Projects.FirstOrDefault(state => state.Id == file.ProjectId);
        if (!_gate.IsReady || project is null || FindTab(file) is not null || File.Exists(Path.Combine(project.Folder, "pack", file.RelativeFile)))
        {
            return (false, false);
        }

        folder.Mark(entry.Id);
        if (!OpenTab(project, saved) || FindTab(file) is not { } tab)
        {
            return (false, false);
        }

        tab.Document.MarkNeverSaved();
        _recovery.Adopt(tab, folder, entry.Id);
        return (true, true);
    }

    // One tab per file: a hint tab of it (the session opened it without a schema) is replaced at its place, as a reload does.
    private bool OpenTab(ProjectState project, OpenedEntry entry)
    {
        var tabs = _documents.Tabs;
        var source = TabSource.ForProject(project.Id, project.DisplayName);
        var hint = tabs.Tabs.FirstOrDefault(tab => string.Equals(tab.PackPath, source.Key, StringComparison.OrdinalIgnoreCase)
            && string.Equals(tab.EntryPath, entry.EntryPath, StringComparison.OrdinalIgnoreCase));
        if (hint is EditableRowsTabViewModel)
        {
            return false;
        }

        if (hint is not null)
        {
            return tabs.Replace(hint, source, entry, _workspace.Schema);
        }

        tabs.Add(source, entry, _workspace.Schema, select: false);
        return true;
    }

    private bool IsListed(ProjectState project) => _projects.Projects.Any(state => state.Id == project.Id);

    private EditableRowsTabViewModel? FindTab(RecoveryFileState file) => _documents.EditableTabs.FirstOrDefault(tab =>
        tab.ProjectId == file.ProjectId && string.Equals(tab.RelativeFile, file.RelativeFile, StringComparison.OrdinalIgnoreCase));

    private bool IsStill(EditableRowsTabViewModel tab, RowsDocument document, object token) =>
        _documents.Tabs.Tabs.Contains(tab) && ReferenceEquals(tab.Document, document) && ReferenceEquals(document.StateToken, token);

    // True when the file of the tab is the one the backup was based on.
    private bool IsBase(EditableRowsTabViewModel tab, RecoveryFileState file) =>
        file is { BaseLength: { } length, BaseHash: { } hash } && _documents.KnownFingerprint(tab) is { ContentHash: { } known } now
        && now.Length == length && string.Equals(known, hash, StringComparison.OrdinalIgnoreCase);

    // Null: the question is not wanted any more, or the gate is closed.
    private Task<RecoveryAnswer?> AskAsync(RecoveryQuestion question, Backup backup, Func<bool> stillWanted) =>
        _gate.AskAsync(stillWanted, () => _dialogs.Ask(question, Shown(backup.File), backup.Entry.SavedAt));

    private static void DropWhenAsked(RecoveryAnswer answer, Backup backup)
    {
        if (answer == RecoveryAnswer.Drop)
        {
            backup.Folder.Delete(backup.Entry.Id);
        }
    }

    // The runner is free a moment before the tab has the result of its build: such a tab would be passed over as "building".
    private bool IsReady() => _sessionSettled() && _workspace.Catalog is not null && _workspace.Schema?.Schema is not null
        && !_workspace.HasPendingReload && !_workspace.IsBusy && !_runner.IsRunning && !_documents.IsClosing && !_objectsBusy() && !_paused()
        && _objects?.ObjectTabs.Any(tab => tab.State == ObjectTabState.Building) != true;

    private (RecoveryFolder Folder, Guid Id, string Line) Unusable(Backup backup, string reason) =>
        (backup.Folder, backup.Entry.Id, $"{Shown(backup.File)}: {reason}");

    private string Shown(RecoveryFileState file)
    {
        var name = _projects.Projects.FirstOrDefault(state => state.Id == file.ProjectId)?.DisplayName;
        var path = DisplayText.Safe(file.RelativeFile, 200);
        return name is null ? path : $"{DisplayText.Safe(name, 100)}: {path}";
    }

    private bool IsThisGame(string gameId) => string.Equals(gameId, _gameId, StringComparison.OrdinalIgnoreCase);

    private sealed record Backup(RecoveryFolder Folder, RecoveryEntry Entry, RecoveryFileState File);
}
