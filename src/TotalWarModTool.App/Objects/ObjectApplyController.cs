using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using TotalWarModTool.Editing;
using TotalWarModTool.Logging;
using TotalWarModTool.Objects;
using TotalWarModTool.Operations;
using TotalWarModTool.UndoRedo;

namespace TotalWarModTool.App;

/// <summary>
/// Writes the text of an object tab into the active project: parses and diffs through the runner (run A), asks the questions of the plan,
/// writes through the runner (run B), records the undo step and rebuilds the tab. Lives on the UI thread; created by the composition root after
/// the <see cref="ObjectsController"/> and the <see cref="DocumentsController"/>. Writes only through <see cref="ProjectWriter"/> (and the
/// <see cref="FileContentsStep"/> it returns).
/// </summary>
public sealed partial class ObjectApplyController
{
    // The cap of the error lines in a dialog is CappedLines.MaxLines; a detail of a foreign file is cut after this many characters.
    private const int MaxDetailChars = 300;

    // The subject of the log lines of an apply.
    private const string ApplySubject = "An apply of an object";

    private readonly ObjectsController _objects;
    private readonly ProjectsController _projects;
    private readonly DocumentsController _documents;
    private readonly ActionHistory _history;
    private readonly IOperationRunner _runner;
    private readonly IObjectDialogs _dialogs;
    private readonly string _trashRoot;
    private readonly IAppLog _log;
    private readonly AppTexts _texts;
    private readonly TimeProvider _time;

    // Where each recorded step came from, so that an undo can find the tab again. Weak: a step that leaves the history is not kept alive here.
    private readonly ConditionalWeakTable<FileContentsStep, StepOrigin> _origins = new();

    // One write at a time (an apply or a copy): the questions are modal, but the commands may be asked again between two runs.
    private bool _applying;

    // The object tabs whose close question is open, and the state of the question when the app is closed (like DocumentsController).
    private readonly HashSet<ObjectTabViewModel> _closing = [];
    private bool _closingApp;
    private bool _appCloseConfirmed;

    // The questions of LeaveAsync (with the apply that may follow) and of DiscardRestored that are open. A count: a dialog pumps messages,
    // so a second one may start.
    private int _leaving;

    // The tab whose text could not be applied yet: shown, and built when the text waits for that, as soon as every question and close is over.
    private ObjectTabViewModel? _returnTo;

    private sealed record StepOrigin(ObjectTabViewModel Tab, ObjectRef Object);

    private abstract record CheckOutcome;

    private sealed record CheckErrors(IReadOnlyList<BlockDiagnostic> Diagnostics) : CheckOutcome;

    private sealed record CheckNothing : CheckOutcome;

    private sealed record CheckPlanned(ObjectChanges Changes, ProjectSnapshot Snapshot, WritePlan Plan) : CheckOutcome;

    private sealed record CheckInput(ObjectStores Stores, ObjectBuildResult Result, string Text, string ProjectFolder, string ProjectName, string Item);

    public ObjectApplyController(ObjectsController objects, ProjectsController projects, DocumentsController documents, ActionHistory history,
        IOperationRunner runner, IObjectDialogs dialogs, string trashRoot, IAppLog log, AppTexts texts, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentException.ThrowIfNullOrWhiteSpace(trashRoot);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(time);
        _objects = objects;
        _projects = projects;
        _documents = documents;
        _history = history;
        _runner = runner;
        _dialogs = dialogs;
        _trashRoot = trashRoot;
        _log = log;
        _texts = texts;
        _time = time;
        documents.FileContentsStepApplied += OnContentsStepApplied;

        // The close of an object tab with unapplied text asks first; every other tab goes on to the guard the documents set before.
        var tabs = documents.Tabs;
        var previous = tabs.CanClose;
        tabs.CanClose = tab => tab is ObjectTabViewModel objectTab ? CanCloseObjectTab(objectTab, previous) : previous?.Invoke(tab) ?? true;
    }

    /// <summary>Raised after an apply changed the files of the project (the explorer lists them again).</summary>
    public event EventHandler<Guid>? FilesChanged;

    /// <summary>The apply of the tab (the ApplyCommand). Does nothing when the tab's ApplyDisabledReason is not null (logged).</summary>
    public async Task ApplyAsync(ObjectTabViewModel tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (_applying)
        {
            return;
        }

        _applying = true;
        try
        {
            await ApplyCoreAsync(tab);
        }
        finally
        {
            _applying = false;
            tab.RefreshApplyState();
        }
    }

    /// <summary>
    /// Asked before a tab with unapplied text moves on: Apply (applies; true when it worked), Discard (DiscardText, true), Cancel (false).
    /// Apply on a text that waits for its first build says so and gives false; the tab is shown and built as soon as no close is under way.
    /// </summary>
    public async Task<bool> LeaveAsync(ObjectTabViewModel tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (!tab.HasUnappliedText)
        {
            return true;
        }

        _leaving++;
        try
        {
            return await AskAndLeaveAsync(tab);
        }
        finally
        {
            _leaving--;
            ReturnToTab();
        }
    }

    private async Task<bool> AskAndLeaveAsync(ObjectTabViewModel tab)
    {
        switch (_dialogs.AskUnapplied(Shown(tab.Current.DisplayKey)))
        {
            case SaveChoice.Save:
                if (tab.IsTextWaiting)
                {
                    _returnTo = tab;
                    _dialogs.ShowMessage(_texts.ObjectsApplyErrorsTitle, _texts.RecoveryWaitingText);
                    return false;
                }

                // A tab that cannot apply says why; leaving without the text being applied or discarded would lose it.
                if (tab.ApplyDisabledReason is { } reason)
                {
                    if (tab.RestoredBase is not null)
                    {
                        _returnTo = tab;                // the question about the text is open: the user has to see the tab for it
                    }

                    _dialogs.ShowMessage(_texts.ObjectsApplyErrorsTitle, reason);
                    return false;
                }

                await ApplyAsync(tab);
                return !tab.HasUnappliedText;
            case SaveChoice.Discard:
                tab.DiscardText();
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// "Discard restored text" of the tab (the DiscardRestoredCommand): asks, then discards. Does nothing while something else is decided or the
    /// tab builds.
    /// </summary>
    public void DiscardRestored(ObjectTabViewModel tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (IsDeciding || !CanDiscardRestored(tab))
        {
            return;
        }

        _leaving++;
        try
        {
            // Checked again: the dialog pumps messages.
            if (_dialogs.AskDiscardRestored(Shown(tab.Current.DisplayKey)) && CanDiscardRestored(tab))
            {
                tab.DiscardText();
            }
        }
        finally
        {
            _leaving--;
            ReturnToTab();
        }
    }

    private static bool CanDiscardRestored(ObjectTabViewModel tab) => tab.HasRestoredText && tab.State != ObjectTabState.Building;

    // Only when nothing is decided any more: a build that ends under an open close could not ask its question. The last one that ends does it.
    private void ReturnToTab()
    {
        if (_leaving > 0 || _closing.Count > 0 || _closingApp || _returnTo is not { } tab)
        {
            return;
        }

        _returnTo = null;
        if (!_objects.ObjectTabs.Contains(tab))
        {
            return;
        }

        // The selection builds an Idle tab. Such a build may be over already, with the text over its base or cancelled; no second one then.
        var before = tab.State;
        _documents.Tabs.SelectedTab = tab;
        if (tab.IsTextWaiting && tab.State == before)
        {
            tab.BuildHandler?.Invoke(tab);
        }
    }

    /// <summary>
    /// An apply or a copy, a question about unapplied text or a close is under way, until the window has closed. Nobody else may put text into the
    /// object tabs or ask about it then: the questions covered the tabs as they were.
    /// </summary>
    internal bool IsDeciding => _applying || _leaving > 0 || _closing.Count > 0 || _closingApp || _appCloseConfirmed;

    /// <summary>True when an object tab has text that is not applied. Only asks, so it may be called where no dialog may open (the Windows logoff).</summary>
    public bool HasUnappliedText => _objects.ObjectTabs.Any(tab => tab.HasUnappliedText);

    /// <summary>
    /// Like <c>DocumentsController.RequestAppClose</c>, for the object tabs with unapplied text: true when the window may close (no such tab, or the
    /// question was answered with apply or discard before); false when an operation runs, a question is open, or the question is started now and
    /// <paramref name="close"/> is called when it ended with "go on". The composition root asks this first, then the documents.
    /// </summary>
    /// <param name="close">Closes the window again after the question.</param>
    /// <param name="refused">Called once when this request ends without the window being closed. Not called when a question is merely open.</param>
    public bool RequestAppClose(Action close, Action? refused = null)
    {
        ArgumentNullException.ThrowIfNull(close);
        if (_runner.IsRunning)
        {
            // A confirmation that was given before this event and is not used now is void: the operation may change what is open.
            _appCloseConfirmed = false;

            // While the question of an earlier request is open (or its apply runs), that request is still to be answered: its report counts.
            if (!_closingApp)
            {
                refused?.Invoke();
            }

            return false;
        }

        if (_appCloseConfirmed)
        {
            _appCloseConfirmed = false;
            return true;
        }

        if (!_objects.ObjectTabs.Any(tab => tab.HasUnappliedText))
        {
            return true;
        }

        if (!_closingApp)
        {
            _closingApp = true;
            ConfirmAppCloseDetached(close, refused);
        }

        return false;
    }

    /// <summary>The tab a <see cref="FileContentsStep"/> came from, if it is still open and shows the same object; null otherwise.</summary>
    internal ObjectTabViewModel? TabOf(FileContentsStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return _origins.TryGetValue(step, out var origin) && _objects.ObjectTabs.Contains(origin.Tab) && origin.Tab.Current.Equals(origin.Object)
            ? origin.Tab
            : null;
    }

    private bool CanCloseObjectTab(ObjectTabViewModel tab, Func<TabViewModel, bool>? previous)
    {
        if (!tab.HasUnappliedText)
        {
            return previous?.Invoke(tab) ?? true;
        }

        if (_closing.Add(tab))
        {
            ConfirmCloseDetached(tab);
        }

        return false;
    }

    // async void on purpose, as the guards of the documents: a close guard cannot be awaited, and what can go wrong at the edge is logged here.
    private async void ConfirmCloseDetached(ObjectTabViewModel tab)
    {
        try
        {
            if (await LeaveAsync(tab))
            {
                _documents.Tabs.CloseWithoutAsking(tab);
            }
        }
        catch (Exception ex) when (IsEdgeFailure(ex))
        {
            _log.Error("Closing an object tab with unapplied text failed unexpectedly.", ex);
        }
        finally
        {
            _closing.Remove(tab);
            ReturnToTab();
        }
    }

    private async void ConfirmAppCloseDetached(Action close, Action? refused)
    {
        var goOn = false;
        try
        {
            // One question per tab, in tab order; a "cancel" (or an apply that did not work) stops the close, nothing more is asked.
            var left = true;
            foreach (var tab in _objects.ObjectTabs.Where(tab => tab.HasUnappliedText).ToList())
            {
                if (!await LeaveAsync(tab))
                {
                    left = false;
                    break;
                }
            }

            goOn = left;
        }
        catch (Exception ex) when (IsEdgeFailure(ex))
        {
            _log.Error("Closing the app with unapplied object text failed unexpectedly.", ex);
        }
        finally
        {
            _closingApp = false;
            if (!goOn)
            {
                refused?.Invoke();
            }

            ReturnToTab();
        }

        if (goOn)
        {
            // Set before the window is closed again: that Closing event must not ask a second time.
            _appCloseConfirmed = true;
            try
            {
                close();
            }
            catch
            {
                refused?.Invoke();
                throw;
            }
        }
    }

    // The undo or redo of an apply ran: the tab it came from (if it is still open and shows the same object) is selected and built again. Text
    // typed since the apply is not thrown away: the tab keeps it and is marked as outdated instead.
    private void OnContentsStepApplied(object? sender, FileContentsStep step)
    {
        try
        {
            SelectAndRebuild(step);
        }
        finally
        {
            CheckObjectTabsDetached();
        }
    }

    private void SelectAndRebuild(FileContentsStep step)
    {
        if (TabOf(step) is not { } tab)
        {
            return;
        }

        _documents.Tabs.SelectedTab = tab;
        if (tab.HasUnappliedText)
        {
            tab.MarkStale();
            return;
        }

        tab.BuildHandler?.Invoke(tab);
    }

    // Every other object tab built from the files of the step is outdated now; the tab of the step is rebuilt (or marked) above and skipped
    // by the check while it builds.
    private async void CheckObjectTabsDetached()
    {
        try
        {
            await _objects.CheckStaleAsync();
        }
        catch (Exception ex) when (IsEdgeFailure(ex))
        {
            _log.Error("Checking the object tabs after an undo or redo failed unexpectedly.", ex);
        }
    }

    /// <summary>The text of a failed write for the dialog: the kind and the file; for a failed rollback every file with its state.</summary>
    internal string FailureMessage(WriteFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        var file = Shown(failure.File ?? string.Empty);
        var detail = Shown(failure.Detail);
        switch (failure.Kind)
        {
            case WriteFailureKind.FileChanged:
                return _texts.ObjectsApplyFileChanged(file);
            case WriteFailureKind.FileUnknown:
                return _texts.ObjectsApplyFileUnknown(file, detail);
            case WriteFailureKind.RollbackFailed:
                var states = failure.Files.Select(entry => _texts.ObjectsApplyFileState(Shown(entry.RelativeFile), _texts.ObjectsFileStateText(entry.State))).ToList();
                return _texts.ObjectsApplyRollbackFailed(detail) + "\n" + string.Join("\n", CappedLines.Of(states, _texts.ReportMoreLines));
            default:
                return _texts.ObjectsApplyWriteFailed(detail);
        }
    }

    private async Task ApplyCoreAsync(ObjectTabViewModel tab)
    {
        // The check of the text comes first: what it already knows (errors, an empty diff) is refused here, with no dialog.
        tab.Check();
        if (tab.ApplyDisabledReason is { } reason)
        {
            _log.Info("An apply of an object was refused: " + DisplayText.Safe(reason));
            return;
        }

        if (_objects.EnsureStores() is not { } stores || _projects.Active is not { IsUsable: true } project)
        {
            return;
        }

        // The load order is the one of the build: the snapshot and the diff belong to the baseline the text was edited from.
        var started = tab.Current;
        var result = tab.Result!;
        var input = new CheckInput(stores, result, tab.Text, project.Folder, project.DisplayName, Shown(started.DisplayKey));

        // Run A: parse, diff, snapshot, plan without answers.
        OperationOutcome<CheckOutcome>? checkRun = null;
        try
        {
            checkRun = await _runner.RunAsync(_texts.ObjectsApplyChecking,
                (progress, ct) => Check(input, _objects.IntegerKeys(stores, result.Order, ct), progress, ct));
        }
        catch (Exception ex) when (IsEdgeFailure(ex))
        {
            _log.Error("Checking the text of an object could not be started.", ex);
        }
        finally
        {
            tab.RefreshApplyState();
        }

        if (!StillShows(tab, started, result))
        {
            _log.Info("An apply of an object was dropped: the tab moved on to another object while the text was checked.");
            return;
        }

        if (checkRun is not { Status: OperationStatus.Completed, Value: { } outcome })
        {
            _log.Info("An apply of an object ended without a result: " + (checkRun?.Status.ToString() ?? "not started") + ".");
            return;
        }

        switch (outcome)
        {
            case CheckErrors errors:
                var shownErrors = errors.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
                _log.Warn($"The text of an object was refused: {shownErrors.Count} errors.");
                _dialogs.ShowMessage(_texts.ObjectsApplyErrorsTitle, ErrorsMessage(shownErrors));
                return;
            case CheckNothing:
                _log.Info("The text of an object has no change to write.");
                _dialogs.ShowMessage(_texts.ObjectsApply, _texts.ObjectsApplyResultNothing);
                return;
            case CheckPlanned planned:
                await WriteAsync(tab, started, result, project, stores, planned);
                return;
        }
    }

    private async Task WriteAsync(ObjectTabViewModel tab, ObjectRef started, ObjectBuildResult result, ProjectState project, ObjectStores stores, CheckPlanned planned)
    {
        var description = "Apply: " + DisplayText.Safe(started.Table) + " " + DisplayText.Safe(started.DisplayKey);
        if (await WritePlannedAsync(planned.Changes, planned.Snapshot, planned.Plan, project, stores, description, () => StillShows(tab, started, result), tab,
                ApplySubject) is not { } written)
        {
            return;
        }

        var (step, plan) = written;
        RememberOrigin(step, tab, started);

        // The text is in the project: its backups go now, also when the rebuild below does not deliver. A tab that moved on was settled then.
        if (StillShows(tab, started, result))
        {
            tab.TextApplied();
        }

        var summary = plan.Summary;
        _log.Info($"Applied {DisplayText.Safe(started.Table)} {DisplayText.Safe(started.DisplayKey)}: {summary.RowsSet + summary.RowsInserted + summary.RowsDeleted} rows, "
            + $"{summary.TextsSet + summary.TextsInserted} texts, {summary.FilesChanged} files changed, {summary.FilesCreated} files created, {summary.Copies} copies.");
        tab.SetApplyResult(summary, CreatedFiles(plan), planned.Changes.Diagnostics.Count(d => d.Severity == DiagnosticSeverity.Warning));
        FilesChanged?.Invoke(this, project.Id);

        // The disk changed, so the object is built again; its result replaces the text. The build comes first: it locks the window before its
        // first await, while the check of the open files below lets input through, and text typed in that gap would be replaced by the rebuild.
        // A build that did not run (another operation) leaves the old result, which no longer matches the disk.
        await _objects.BuildAsync(tab);
        if (ReferenceEquals(tab.Result, result))
        {
            tab.MarkStale();
        }

        // The other open tabs: the grids of the files notice the change at once, and the object tabs built from them are marked outdated.
        await CheckAfterWriteAsync();
    }

    /// <summary>Remembers where a step came from, so that an undo selects and rebuilds that tab (as for an apply).</summary>
    internal void RememberOrigin(FileContentsStep step, ObjectTabViewModel tab, ObjectRef shown)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(shown);
        _origins.AddOrUpdate(step, new StepOrigin(tab, shown));
    }

    /// <summary>What every write ends with after the caller showed its result: DocumentsController.CheckExternalChangesAsync, then ObjectsController.CheckStaleAsync.</summary>
    internal async Task CheckAfterWriteAsync()
    {
        await _documents.CheckExternalChangesAsync();
        await _objects.CheckStaleAsync();
    }

    /// <summary>
    /// The write of a plan that run A made, shared by apply and copy: the questions (answered with a pure second plan), stillValid and the active
    /// project, the lock of grid tabs with unsaved work, run B and the step in the history. Shows every refusal and failure itself; tab (when given)
    /// is refreshed after run B and marked stale when a rollback failed. Returns the recorded step and the plan it wrote; null when nothing was written.
    /// </summary>
    private async Task<(FileContentsStep Step, WritePlan Plan)?> WritePlannedAsync(ObjectChanges changes, ProjectSnapshot snapshot, WritePlan plan,
        ProjectState project, ObjectStores stores, string description, Func<bool> stillValid, ObjectTabViewModel? tab, string subject)
    {
        var schema = stores.Schema.Schema!;
        if (plan.HasErrors)
        {
            ShowPlanErrors(plan);
            return null;
        }

        // The questions: which file, and whether to copy a file of the game. Answered with a pure second plan on this thread.
        if (plan.HasQuestions)
        {
            var targetFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var question in plan.TargetQuestions)
            {
                var shown = question.Candidates.Select(candidate => MessageText.EscapeControlCharacters(candidate)).ToList();
                var chosen = _dialogs.AskTargetFile(Shown(question.Table), question.IsLoc, shown);
                var index = chosen is null ? -1 : shown.IndexOf(chosen);
                if (index < 0)
                {
                    _log.Info($"{subject} was cancelled at the question for the target file.");
                    return null;
                }

                targetFiles[question.IsLoc ? WriteAnswers.LocKey : question.Table] = question.Candidates[index];
            }

            var copiesConfirmed = false;
            if (plan.CopyQuestions.Count > 0)
            {
                var lines = plan.CopyQuestions
                    .Select(question => _texts.ObjectsCopyLine(Shown(question.RelativeFile), question.RowCount, string.Join(", ", question.DeletedKeys.Select(key => Shown(key)))))
                    .ToList();
                if (!_dialogs.AskCopies(lines))
                {
                    _log.Info($"{subject} was cancelled at the question for the copy of a file.");
                    return null;
                }

                copiesConfirmed = true;
            }

            plan = ProjectWritePlan.Compute(changes, snapshot, schema, stores.Graph, project.DisplayName, new WriteAnswers(targetFiles, copiesConfirmed));
            if (plan.HasErrors)
            {
                ShowPlanErrors(plan);
                return null;
            }

            if (plan.HasQuestions)
            {
                _log.Error($"{subject} still has questions in its plan after they were answered.");
                _dialogs.ShowMessage(_texts.ObjectsApplyErrorsTitle, PlanErrorsHeader(1));
                return null;
            }
        }

        // A dialog or a hook may have changed the world while it was open.
        if (!stillValid() || _projects.Active?.Id != project.Id)
        {
            _log.Info($"{subject} was dropped: the tab or the project changed while the questions were open.");
            return null;
        }

        // A grid tab of a target file with unsaved work would lose it to the write.
        foreach (var file in plan.Files)
        {
            if (_documents.FirstTabWithUnsavedWork(_documents.TabsOfFile(project.Id, file.RelativeFile)) is { } unsaved)
            {
                _documents.Tabs.SelectedTab = unsaved;
                _log.Info($"{subject} was refused: a grid tab of a target file has unsaved changes.");
                _dialogs.ShowMessage(_texts.ObjectsApplyErrorsTitle, _texts.ObjectsApplyGridUnsaved(Shown(unsaved.EntryPath)));
                return null;
            }
        }

        // Run B: the write. Cancelling works only before the first file; a write that ran to its end counts even when the run reports a cancel.
        var finalPlan = plan;
        OperationOutcome<WriteOutcome>? writeRun = null;
        try
        {
            writeRun = await _runner.RunAsync(_texts.ObjectsApplyWriting, (progress, ct) =>
            {
                progress.Report(new OperationProgress(0, finalPlan.Files.Count, Shown(finalPlan.Files[0].RelativeFile)));
                return ProjectWriter.Apply(finalPlan, project.Id, project.Folder, description, _trashRoot, _time, ct);
            });
        }
        catch (Exception ex) when (IsEdgeFailure(ex))
        {
            _log.Error($"{subject} could not start its write.", ex);
        }
        finally
        {
            tab?.RefreshApplyState();
        }

        if (writeRun?.Value is not { } outcome)
        {
            _log.Info($"{subject} wrote nothing: " + (writeRun?.Status.ToString() ?? "not started") + ".");
            return null;
        }

        if (outcome.Failure is { } failure)
        {
            _log.Error($"{subject} failed: {failure.Kind}.");
            _dialogs.ShowMessage(_texts.ObjectsApplyFailedTitle, FailureMessage(failure));
            if (failure.Kind == WriteFailureKind.RollbackFailed)
            {
                // The disk is no longer the baseline the text was edited from. Without a tab (a copy) the open object tabs are checked instead.
                if (tab is not null)
                {
                    tab.MarkStale();
                }
                else
                {
                    await _objects.CheckStaleAsync();
                }
            }
            else if (failure.Kind is WriteFailureKind.FileChanged or WriteFailureKind.FileUnknown)
            {
                await _objects.CheckStaleAsync();
            }

            return null;
        }

        var step = outcome.Step!;
        _history.Record(step);
        return (step, plan);
    }

    // The files a plan creates (new files and copies of files of the game), relative to the pack folder of the project.
    internal static List<string> CreatedFiles(WritePlan plan) =>
        plan.Files.Where(file => file.Kind != PlannedFileKind.Changed).Select(file => file.RelativeFile).ToList();

    // Runs inside run A on a pool thread: nothing here touches the UI.
    private static CheckOutcome Check(CheckInput input, NewIntegerKey newKey, IProgress<OperationProgress> progress, CancellationToken ct)
    {
        var stores = input.Stores;
        var result = input.Result;
        var order = result.Order;
        var schema = stores.Schema.Schema!;
        progress.Report(new OperationProgress(0, 4, input.Item));
        var parsed = ObjectTextParser.Parse(input.Text, result.View, result.Category, stores.Graph);
        if (parsed.HasErrors)
        {
            return new CheckErrors(parsed.Diagnostics);
        }

        ct.ThrowIfCancellationRequested();
        progress.Report(new OperationProgress(1, 4, input.Item));
        // The loc table over the whole load order: a text key is taken when any file of the order has it.
        var loc = stores.Loc.Get(order, ct);
        Func<string, bool> locKeyExists = key => loc.TryGet(key, out _);
        ReferenceExists rowExists = (table, column, value) => stores.Tables.Get(table, order, ct).FindByField(column, value).Count > 0;
        var changes = ObjectDiff.Compute(result.View, parsed, result.Category, stores.Graph, rowExists, locKeyExists);
        if (changes.HasErrors)
        {
            return new CheckErrors(changes.Diagnostics);
        }

        if (changes.IsEmpty)
        {
            return new CheckNothing();
        }

        // Spec 5.10: empty integer keys of inserted rows get their value once, here, so the plan with and without answers sees the same keys.
        changes = IntegerKeyAssignment.Assign(changes, stores.Graph, newKey);

        // Spec 5.4: text fields that need a new key get a free one (same store lookups as the reference check); no free key is an error.
        changes = TextKeyAssignment.Assign(changes, stores.Graph, rowExists, locKeyExists);
        if (changes.HasErrors)
        {
            return new CheckErrors(changes.Diagnostics);
        }

        ct.ThrowIfCancellationRequested();
        progress.Report(new OperationProgress(2, 4, input.Item));
        var snapshot = ProjectSnapshotReader.Read(input.ProjectFolder, schema, SnapshotRequest.For(changes), path => stores.Tables.HasPackEntry(order, path, ct), ct);
        progress.Report(new OperationProgress(3, 4, input.Item));
        var plan = ProjectWritePlan.Compute(changes, snapshot, schema, stores.Graph, input.ProjectName, WriteAnswers.None);
        return new CheckPlanned(changes, snapshot, plan);
    }

    // A diagnostic without a line (line 0: from a copy, which has no text) has no line prefix; its detail (the field and the reason) says where.
    private string ErrorsMessage(IReadOnlyList<BlockDiagnostic> errors)
    {
        var lines = errors
            .Select(error => error.Line > 0
                ? _texts.ObjectsApplyErrorLine(error.Line, DiagnosticMessage.Of(error, _texts))
                : string.IsNullOrEmpty(error.Detail) ? _texts.DiagnosticText(error.Kind) : _texts.DiagnosticText(error.Kind) + " " + Shown(error.Detail))
            .ToList();
        return _texts.ObjectsApplyErrorsMessage(errors.Count) + "\n" + string.Join("\n", CappedLines.Of(lines, _texts.ReportMoreLines));
    }

    private void ShowPlanErrors(WritePlan plan)
    {
        _log.Warn($"The plan of an apply was refused: {plan.Errors.Count} problems.");
        var lines = plan.Errors.Select(PlanErrorLine).ToList();
        _dialogs.ShowMessage(_texts.ObjectsApplyErrorsTitle,
            PlanErrorsHeader(plan.Errors.Count) + "\n" + string.Join("\n", CappedLines.Of(lines, _texts.ReportMoreLines)));
    }

    // A key collision names line, key, table, file and the remedy; every other error keeps its file line, with the block line in front when it has one.
    // A collision without a block line (a copy has no text) falls back to the file line, whose detail names the key.
    private string PlanErrorLine(WriteError error)
    {
        if (error is { Kind: WriteErrorKind.KeyAlreadyInFile, Line: > 0, Key: { } key, Table: { } table })
        {
            return _texts.ObjectsWriteErrorKeyAlreadyInFileLine(error.Line, Shown(key), Shown(table), Shown(error.RelativeFile ?? "-"));
        }

        var line = _texts.ObjectsApplyPlanErrorLine(Shown(error.RelativeFile ?? "-"), _texts.WriteErrorText(error.Kind) + " " + Shown(error.Detail));
        return error.Line > 0 ? _texts.ObjectsApplyErrorLine(error.Line, line) : line;
    }

    private string PlanErrorsHeader(int count) => count == 1 ? _texts.ObjectsApplyPlanErrorsMessageOne : _texts.ObjectsApplyPlanErrorsMessage(count);

    // The tab still shows the object and the result the apply started from.
    private static bool StillShows(ObjectTabViewModel tab, ObjectRef started, ObjectBuildResult result) =>
        tab.Current.Equals(started) && ReferenceEquals(tab.Result, result);

    private string Shown(string text) => DisplayText.Safe(text, MaxDetailChars, " (" + _texts.TextShortened + ")");

    private static bool IsEdgeFailure(Exception ex) =>
        ex is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException or Win32Exception;
}
