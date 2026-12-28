using System.IO;
using TotalWarModTool.Logging;
using TotalWarModTool.Session;

namespace TotalWarModTool.App;

/// <summary>
/// Brings the backed up texts of object tabs back into tabs. Two ways share one list of waiting backups: the session hands over the tabs it has
/// just made, before the first of them is built; everything else follows when the app is ready, with a question for a marked backup and a new
/// tab where none fits. A backup leaves the list when it is in a tab or was answered. While no object can be built nothing is attached: such a
/// text could not be applied, only discarded. When the text is in a built tab, it is compared with where it comes from, and asked about when
/// the object or the project is another one. Lives on the UI thread, writes nothing but marks.
/// </summary>
internal sealed class ObjectTextRestorer
{
    private readonly ObjectsController _objects;
    private readonly ProjectsController _projects;
    private readonly TabsViewModel _tabs;
    private readonly RecoveryController _recovery;
    private readonly RecoveryGate _gate;
    private readonly IRecoveryDialogs _dialogs;
    private readonly IAppLog _log;

    private readonly List<Backup> _waiting = [];                    // the oldest first

    // Tabs in which a text could not be put. One may show the text without knowing that it is unapplied, so a second try there would count as
    // done, and the next round would delete the backup of a tab that looks unchanged.
    private readonly HashSet<ObjectTabViewModel> _failed = [];

    // The tabs whose question waits or is open: at most one for each.
    private readonly HashSet<ObjectTabViewModel> _comparing = [];

    public ObjectTextRestorer(ObjectsController objects, ProjectsController projects, TabsViewModel tabs, RecoveryController recovery,
        RecoveryGate gate, IRecoveryDialogs dialogs, IAppLog log)
    {
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(tabs);
        ArgumentNullException.ThrowIfNull(recovery);
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(log);
        _objects = objects;
        _projects = projects;
        _tabs = tabs;
        _recovery = recovery;
        _gate = gate;
        _dialogs = dialogs;
        _log = log;
        objects.BuildEnded += (_, tab) => _ = CompareAsync(tab);        // never throws
    }

    /// <summary>The tabs that got a text.</summary>
    public int Restored { get; private set; }

    /// <summary>There are backups that are in no tab yet.</summary>
    public bool HasWaiting => _waiting.Count > 0;

    /// <summary>
    /// Takes over the backups of object tabs, once, after the read. Of backups with the same history, position and text (a crash between the
    /// write of the own backup and the delete of the one it replaces) only the newest counts; the older files are deleted.
    /// </summary>
    public void Take(IReadOnlyList<(RecoveryFolder Folder, RecoveryEntry Entry)> backups)
    {
        ArgumentNullException.ThrowIfNull(backups);
        foreach (var (folder, entry) in backups.OrderByDescending(backup => backup.Entry.SavedAt))
        {
            var backup = new Backup(folder, entry, entry.Object!, ObjectHistory.Read(entry.Object!.Tab)) { AskFirst = folder.IsMarked(entry.Id) };
            if (_waiting.Find(backup.IsSameAs) is { } newer)
            {
                DropDuplicate(backup, newer);
            }
            else
            {
                _waiting.Add(backup);
            }
        }

        _waiting.Reverse();
    }

    /// <summary>
    /// The unmarked backups whose tab the session has just made go into it. Synchronous, starts no build, asks nothing; never throws: a backup
    /// that fails is logged and stays waiting.
    /// </summary>
    public void AttachToSession()
    {
        if (_gate.IsClosed || !CanBuild())
        {
            return;
        }

        foreach (var backup in _waiting.Where(backup => !backup.AskFirst).ToList())
        {
            try
            {
                // A tab with a result is not one the session has just made.
                if (FindTab(backup) is { Result: null } tab)
                {
                    Attach(backup, tab);
                }
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                LogFailure(backup, exception);
            }
        }
    }

    /// <summary>
    /// The way for every backup that is still waiting, each when the app is ready for it. One that comes to its turn while no object can be
    /// built is postponed, for <see cref="AttachPostponedAsync"/>. Never throws; a backup that fails stays.
    /// </summary>
    public Task AttachRestAsync() => AttachEachAsync(_waiting.ToList());

    /// <summary>
    /// The same way for the backups that <see cref="AttachRestAsync"/> postponed; waits until objects can be built. One that failed there is not
    /// tried again.
    /// </summary>
    public Task AttachPostponedAsync() => AttachEachAsync(_waiting.Where(backup => backup.IsPostponed).ToList());

    private async Task AttachEachAsync(List<Backup> backups)
    {
        foreach (var backup in backups)
        {
            try
            {
                await AttachWhenReadyAsync(backup);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                LogFailure(backup, exception);
            }
        }
    }

    private async Task AttachWhenReadyAsync(Backup backup)
    {
        // The condition belongs into the wait: a loop around a gate that is ready would never give the UI thread back.
        while (await _gate.WaitAsync(backup.IsPostponed ? CanBuild : null))
        {
            // The session may have brought its tabs during the wait or the question, and with them this text.
            if (!_waiting.Contains(backup))
            {
                return;
            }

            if (!_gate.IsReady)
            {
                continue;
            }

            if (!CanBuild())
            {
                if (backup.IsPostponed)
                {
                    continue;                   // gone again since the wait
                }

                backup.IsPostponed = true;
                return;
            }

            if (backup.AskFirst)
            {
                var answer = await _gate.AskAsync(() => _waiting.Contains(backup) && CanBuild(),
                    () => _dialogs.Ask(RecoveryQuestion.Interrupted, Shown(backup), backup.Entry.SavedAt));
                if (answer == RecoveryAnswer.Use)
                {
                    backup.AskFirst = false;
                }
                else if (answer is not null)
                {
                    _waiting.Remove(backup);
                    if (answer == RecoveryAnswer.Drop)
                    {
                        backup.Folder.Delete(backup.Entry.Id);
                    }
                }

                continue;                       // decided again, from what is there now
            }

            await AttachNowAsync(backup);
            return;
        }
    }

    // Everything up to the build is one synchronous stretch.
    private Task AttachNowAsync(Backup backup)
    {
        var found = FindTab(backup);
        var tab = found ?? _objects.CreateTab(backup.History, backup.State.Tab.Position);
        var isBuilt = tab.Result is not null;
        if (isBuilt)
        {
            // The editor draws the text at once; without a result the build sets the mark.
            backup.AskFirst = true;
            TryMark(backup);
        }

        Attach(backup, tab);
        if (found is null)
        {
            _tabs.AddTab(tab, select: false);   // selects it when nothing is selected, and that builds: the backup has to be adopted by now
        }

        if (isBuilt)
        {
            return CompareAsync(tab);           // no build follows that would do it
        }

        return ReferenceEquals(_tabs.SelectedTab, tab) && tab.State == ObjectTabState.Idle ? _objects.BuildAsync(tab) : Task.CompletedTask;
    }

    /// <summary>
    /// Resolves where the restored text of a built tab comes from: accepted at once when it fits, else after the question. Looks at the tab as it
    /// is, whatever build ended, and again after every wait and every answer; a build that ends meanwhile is seen by that. A tab that is not
    /// Ready is left for its next build. Never throws: a question that fails is logged and leaves everything as it is.
    /// </summary>
    private async Task CompareAsync(ObjectTabViewModel tab)
    {
        if (!_comparing.Add(tab))
        {
            return;
        }

        try
        {
            while (!_gate.IsClosed && IsBuilt(tab) && tab.RestoredBase is { } source)
            {
                if (QuestionOf(tab, source) is not { } question)
                {
                    tab.AcceptRestoredText();
                    return;
                }

                // Not true: something else is there now, or the end; the loop finds out.
                if (await _gate.AskAsync(() => Holds(tab, source) && QuestionOf(tab, source) == question,
                    () => TryAnswer(tab, source, question, Ask(tab, source, question))) == true)
                {
                    return;
                }
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _log.Error($"The question about the restored text of \"{Shown(tab.Current)}\" failed; the text stays as it is.", exception);
        }
        finally
        {
            _comparing.Remove(tab);
        }
    }

    // Directly after the dialog, which pumped messages. False, and nothing is done: the answer came too late, because the tab builds, is closed
    // or holds another text, the app ends, or the question is another one now (or none). "Discard" does not depend on what was asked.
    private bool TryAnswer(ObjectTabViewModel tab, RestoredBase source, OpenQuestion question, RecoveryAnswer answer)
    {
        if (_gate.IsClosed || !Holds(tab, source))
        {
            return false;
        }

        if (answer == RecoveryAnswer.Drop)
        {
            tab.DiscardText();
            return true;
        }

        if (QuestionOf(tab, source) != question)
        {
            return false;
        }

        if (answer == RecoveryAnswer.Use)
        {
            tab.AcceptRestoredText();
        }

        return true;
    }

    // Whether the controller would refuse a build now; an operation that runs is the business of the gate.
    private bool CanBuild() => _objects.MissingReason() is null;

    private bool IsBuilt(ObjectTabViewModel tab) => tab.State == ObjectTabState.Ready && _tabs.Tabs.Contains(tab);

    private bool Holds(ObjectTabViewModel tab, RestoredBase source) => IsBuilt(tab) && ReferenceEquals(tab.RestoredBase, source);

    private OpenQuestion? QuestionOf(ObjectTabViewModel tab, RestoredBase source) =>
        QuestionOf(source, tab.Text, tab.BaselineText, _projects.Active?.Id);

    // Null: nothing to ask. The project comes first, because the text could go into the wrong mod. An empty base is an unknown one.
    private static OpenQuestion? QuestionOf(RestoredBase source, string text, string baseline, Guid? activeProject)
    {
        if (string.Equals(text, baseline, StringComparison.Ordinal))
        {
            return null;
        }

        if (source.ProjectId is { } project && project != activeProject)
        {
            return new OpenQuestion(OtherProject: true, activeProject);
        }

        return source.BaselineText.Length > 0 && !string.Equals(source.BaselineText, baseline, StringComparison.Ordinal)
            ? new OpenQuestion(OtherProject: false, null)
            : null;
    }

    private RecoveryAnswer Ask(ObjectTabViewModel tab, RestoredBase source, OpenQuestion question)
    {
        var name = Shown(tab.Current);
        if (!question.OtherProject)
        {
            return _dialogs.Ask(RecoveryQuestion.ObjectChanged, name, source.SavedAt);
        }

        // A backup may have the id of its project without the name.
        var saved = source.ProjectName ?? _projects.Projects.FirstOrDefault(state => state.Id == source.ProjectId)?.DisplayName
            ?? source.ProjectId.ToString()!;
        return _dialogs.AskProject(name, source.SavedAt, ShownProject(saved), _projects.Active is { } active ? ShownProject(active.DisplayName) : null);
    }

    // The text first: adopted before, the next round would delete the backup when the text did not get in and the tab stays unchanged.
    private void Attach(Backup backup, ObjectTabViewModel tab)
    {
        var (state, entry) = (backup.State, backup.Entry);
        try
        {
            tab.RestoreText(state.Text, new RestoredBase(state.BaselineText, state.ProjectId, state.ProjectName, entry.SavedAt));
        }
        catch
        {
            _failed.Add(tab);
            throw;
        }

        _recovery.Adopt(tab, backup.Folder, entry.Id);
        _waiting.Remove(backup);
        Restored++;
    }

    // The first tab that shows the same object of the same history and holds nothing of its own.
    private ObjectTabViewModel? FindTab(Backup backup) => _objects.ObjectTabs.FirstOrDefault(tab =>
        tab.State != ObjectTabState.Building && !tab.HasUnappliedText && !_failed.Contains(tab)
        && tab.Position == backup.State.Tab.Position && tab.History.SequenceEqual(backup.History));

    // The mark is on the newer one before the older one goes, so that a crash in between never loses it.
    private void DropDuplicate(Backup older, Backup newer)
    {
        if (older.AskFirst)
        {
            newer.AskFirst = true;
            if (!TryMark(newer))
            {
                return;                         // the older one keeps the mark, for the next start
            }
        }

        older.Folder.Delete(older.Entry.Id);
        older.Folder.RemoveIfEmpty();
    }

    // A mark is a precaution: without it the text comes back all the same.
    private bool TryMark(Backup backup)
    {
        try
        {
            backup.Folder.Mark(backup.Entry.Id);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            _log.Error("The backup of an object text could not be marked.", exception);
            return false;
        }
    }

    private void LogFailure(Backup backup, Exception exception) =>
        _log.Error($"The backed up text of \"{Shown(backup)}\" could not be restored without an error.", exception);

    private string Shown(Backup backup) => Shown(backup.History[backup.State.Tab.Position]);

    private string Shown(ObjectRef shown) =>
        $"{DisplayText.Safe(shown.Table, 100, ShortenedMarker)}: {DisplayText.Safe(shown.DisplayKey, 200, ShortenedMarker)}";

    private string ShownProject(string name) => DisplayText.Safe(name, 100, ShortenedMarker);

    private string ShortenedMarker => " (" + _tabs.Texts.TextShortened + ")";

    // What is to be asked about a text in a built tab. ActiveProject is set only for the question about the project (null: none is active).
    private readonly record struct OpenQuestion(bool OtherProject, Guid? ActiveProject);

    private sealed class Backup(RecoveryFolder folder, RecoveryEntry entry, RecoveryObjectState state, IReadOnlyList<ObjectRef> history)
    {
        public RecoveryFolder Folder => folder;

        public RecoveryEntry Entry => entry;

        public RecoveryObjectState State => state;

        public IReadOnlyList<ObjectRef> History => history;

        /// <summary>An earlier try to show it did not end well (or an own one): not put in without a question.</summary>
        public bool AskFirst { get; set; }

        /// <summary>Its turn came while no object could be built.</summary>
        public bool IsPostponed { get; set; }

        public bool IsSameAs(Backup other) => State.Tab.Position == other.State.Tab.Position
            && string.Equals(State.Text, other.State.Text, StringComparison.Ordinal) && History.SequenceEqual(other.History);
    }
}
