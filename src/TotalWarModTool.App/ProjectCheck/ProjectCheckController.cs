using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TotalWarModTool.Launch;
using TotalWarModTool.Logging;
using TotalWarModTool.Objects;
using TotalWarModTool.Operations;
using TotalWarModTool.ProjectCheck;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App;

/// <summary>
/// The check of the projects in the app: runs it on request or before a start, keeps the last result and finds out silently whether the
/// project files or the playset changed since. Ignores findings and jumps from a row to its file or object. Lives on the UI thread; plan,
/// check and comparison read files on pool threads. One per game profile. Writes only the ignored findings.
/// </summary>
internal sealed class ProjectCheckController
{
    private readonly WorkspaceController _workspace;
    private readonly ProjectsController _projects;
    private readonly PlaysetsController _playsets;
    private readonly ObjectsController _objects;
    private readonly IgnoredFindingsStore _ignored;
    private readonly IOperationRunner _runner;
    private readonly IAppLog _log;
    private readonly AppTexts _texts;
    private readonly TimeProvider _time;
    private readonly SilentCheck _staleCheck;

    public ProjectCheckController(WorkspaceController workspace, ProjectsController projects, PlaysetsController playsets, ObjectsController objects,
        IgnoredFindingsStore ignored, IOperationRunner runner, IAppLog log, AppTexts texts, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(playsets);
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(ignored);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(time);
        _workspace = workspace;
        _projects = projects;
        _playsets = playsets;
        _objects = objects;
        _ignored = ignored;
        _runner = runner;
        _log = log;
        _texts = texts;
        _time = time;
        _staleCheck = new SilentCheck(CanCompare, CompareAsync);

        workspace.Changed += (_, _) => OnStateChanged();
        objects.Changed += (_, _) => OnStateChanged();
        playsets.Changed += (_, _) => OnStateChanged();
        projects.Changed += (_, _) => OnStateChanged();
        projects.OperationStateChanged += (_, _) => OnStateChanged();
        ignored.Changed += (_, _) => RaiseChanged();
        ignored.Problem += (_, problem) => _log.Warn(problem);
    }

    /// <summary>Why no check can run on request: no game, no schema, an operation runs, no project to check. Null when it can.</summary>
    public string? DisabledReason => _objects.EnvironmentReason() ?? (HasProjectToCheck() ? null : _texts.ProjectCheckNoProject);

    public ProjectCheckSnapshot? Snapshot { get; private set; }

    /// <summary>
    /// Goes up when a run starts and again when it ends, however it ends. A comparison that overlapped a run compared with a result that may be
    /// gone.
    /// </summary>
    internal int RunSteps { get; private set; }

    /// <summary>Snapshot, DisabledReason, an ignored finding or the answer to a jump reason may have changed. Raised on the UI thread.</summary>
    public event EventHandler? Changed;

    /// <summary>The read of a comparison, on a pool thread; a test replaces it to count or fail it.</summary>
    internal Func<IReadOnlyList<string>, CheckedFiles> ReadFiles { get; set; } = folders => CheckedFiles.Read(folders, CancellationToken.None);

    /// <summary>The projects of the playset and the active project. Does nothing while DisabledReason is set.</summary>
    public async Task CheckAsync()
    {
        if (DisabledReason is null && _workspace.Catalog is { } catalog)
        {
            await RunAsync("request", _playsets.Selected, catalog, includeActive: true);
        }
    }

    /// <summary>Only the projects of this playset. The result becomes Snapshot too. Never throws.</summary>
    public Task<ProjectCheckRun> CheckForStartAsync(Playset playset, PackCatalogResult catalog)
    {
        ArgumentNullException.ThrowIfNull(playset);
        ArgumentNullException.ThrowIfNull(catalog);
        return RunAsync("start", playset, catalog, includeActive: false);
    }

    /// <summary>Compares the project files and the playset with those of the shown result, silently and off the UI thread. Never throws.</summary>
    public void RequestStaleCheck() => _staleCheck.Request();

    /// <summary>The comparison started last; for tests.</summary>
    internal Task StaleCheckAsync() => _staleCheck.Current;

    public bool IsIgnored(Guid projectId, FindingIdentity finding) => _ignored.IsIgnored(projectId, finding);

    /// <summary>The alerts of the project that are not ignored.</summary>
    public int OpenAlerts(CheckedProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return project.OpenAlerts(finding => IsIgnored(project.Project.Id, finding));
    }

    /// <summary>The project left the list, or its file is protected; null when findings can be ignored.</summary>
    public string? IgnoreDisabledReason(LaunchProjectInfo project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return RemovedReason(project) ?? (_ignored.IsProtected(project.Id) ? _texts.ProjectCheckIgnoreProtected : null);
    }

    /// <summary>
    /// False when the change could not be saved; it counts for this session then. The caller checks IgnoreDisabledReason first: for a protected
    /// file this throws InvalidOperationException before any change.
    /// </summary>
    public bool SetIgnored(Guid projectId, FindingIdentity finding, bool ignored)
    {
        try
        {
            _ignored.Set(projectId, finding, ignored);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error("An ignored finding could not be saved.", ex);
            return false;
        }
    }

    /// <summary>
    /// The project left the list or is not active; null when its rows can be shown. The project to activate has the name the list shows now,
    /// not the one of the check.
    /// </summary>
    public string? JumpDisabledReason(LaunchProjectInfo project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return RemovedReason(project)
            ?? (project.Id == _projects.ActiveId
                ? null
                : _texts.ProjectCheckActivateProject(FindingLines.Safe(LaunchProjectInfos.NameOf(_projects, project.Id))));
    }

    /// <summary>Opens the project file of the row and selects the row.</summary>
    public Task<JumpOutcome> ShowInTableAsync(CheckedRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return _objects.OpenRowOfSourceAsync(row.Row.Provenance.Source, row.Row.Provenance.EntryPath, row.KeyValues);
    }

    /// <summary>Opens the first object target with the caret on the row and on the field of its first open alert, else of its first finding with a field.</summary>
    public void ShowInObject(Guid projectId, CheckedRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.ObjectTargets.Count == 0)
        {
            return;
        }

        var target = row.ObjectTargets[0];
        var finding = row.Findings.FirstOrDefault(found => found.Level == CheckLevel.Alert && !IsIgnored(projectId, found.Identity))
            ?? row.Findings.FirstOrDefault(found => found.Finding.Field is not null);
        _objects.OpenObjectAt(new ObjectRef(target.Table, target.KeyValues, null),
            new RowTarget(new ObjectId(row.Table, row.KeyValues), finding?.Finding.Field));
    }

    /// <summary>Sets what the window shows, for states a test cannot produce with a real run.</summary>
    internal void SetSnapshotForTest(ProjectCheckSnapshot snapshot)
    {
        Snapshot = snapshot;
        RaiseChanged();
    }

    private async Task<ProjectCheckRun> RunAsync(string trigger, Playset? playset, PackCatalogResult catalog, bool includeActive)
    {
        var watch = Stopwatch.StartNew();
        var run = ProjectCheckRun.Failed;
        CheckOutput? output = null;
        ProjectState? unusableActive = null;
        try
        {
            if (_objects.EnsureStores() is { } stores && _workspace is { Profile: { } profile, Location: { } location })
            {
                var infos = _playsets.ProjectInfos();
                var request = new CheckPlanRequest(profile, location.InstallPath, catalog, playset, infos, ActiveOf(infos), includeActive);
                unusableActive = includeActive && request.ActiveProject is null ? _projects.Active : null;
                var requiredFields = _objects.RequiredFields;
                var categoryTables = _objects.CategoryTables;
                OperationOutcome<CheckOutput> outcome;
                RunSteps++;
                try
                {
                    outcome = await _runner.RunAsync(_texts.ProjectCheckOperation,
                        (progress, ct) => Work(request, stores, requiredFields, categoryTables, progress, ct));
                }
                finally
                {
                    // No await from here to Show: a comparison that started in between would take the old files for those of the ended run.
                    RunSteps++;
                }

                // A cancel that came too late brings a value too: the status decides.
                (run, output) = outcome.Status switch
                {
                    OperationStatus.Completed => (ProjectCheckRun.Done, outcome.Value),
                    OperationStatus.Cancelled => (ProjectCheckRun.Cancelled, null),
                    _ => (ProjectCheckRun.Failed, null),
                };
            }
            else
            {
                _log.Warn("The projects could not be checked: there is no game or no schema.");
            }
        }
        catch (Exception ex)
        {
            // Making the stores or the runner itself failed, not the work. Whatever it was, it must not keep the game from starting.
            _log.Error("The check of the projects failed.", ex);
        }

        Show(trigger, playset, run, output, unusableActive, watch.ElapsedMilliseconds);
        return run;
    }

    // Runs inside the operation, on a pool thread: no state of the controller.
    private static CheckOutput Work(CheckPlanRequest request, ObjectStores stores, IReadOnlyList<RequiredField> requiredFields,
        IReadOnlyCollection<string> categoryTables, IProgress<OperationProgress> progress, CancellationToken ct)
    {
        var plan = CheckPlanner.Plan(request);

        // Before the tables are read, so that a change during the run counts as one after it.
        var files = CheckedFiles.Read(FoldersOf(plan.Passes.SelectMany(pass => pass.Projects)), ct);
        var result = ProjectChecker.Run(plan, stores.Tables, stores.Graph, requiredFields, categoryTables, progress, ct);
        var warnings = plan.Passes.SelectMany(pass => pass.Order.Warnings).Where(ExplainsFindings).Distinct().ToList();
        return new CheckOutput(result, warnings, files, plan.Passes.Count);
    }

    private static bool ExplainsFindings(LoadOrderWarning warning) =>
        warning.Problem is LoadOrderProblem.ModPackMissing or LoadOrderProblem.UsedModsMissing or LoadOrderProblem.UsedModsUnreadable;

    // Each folder once: the stamp of a run and the one of a comparison must cover the same folders.
    private static IReadOnlyList<string> FoldersOf(IEnumerable<LaunchProjectInfo> projects) =>
        projects.Select(project => Path.TrimEndingDirectorySeparator(project.Folder)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    // Takes over the end of a run. Without an output only how it ended is new.
    private void Show(string trigger, Playset? playset, ProjectCheckRun run, CheckOutput? output, ProjectState? unusableActive, long milliseconds)
    {
        if (output is not null)
        {
            // As an entry of the playset it is in the result already.
            var missingActive = unusableActive is null || output.Result.MissingEntries.Any(entry => entry.Entry.ProjectId == unusableActive.Id)
                ? null
                : unusableActive.DisplayName;
            Snapshot = new ProjectCheckSnapshot(_time.GetUtcNow(), playset, output.Result, output.Warnings, output.Files, false, run, missingActive);
        }
        else
        {
            Snapshot = Snapshot is { } previous
                ? previous with { Run = run }
                : new ProjectCheckSnapshot(_time.GetUtcNow(), playset, null, [], null, false, run);
        }

        // State and numbers only: no names, keys or values.
        _log.Info($"Project check ({trigger}): {run}, {(output is null ? string.Empty : Numbers(output) + ", ")}{milliseconds} ms.");

        _staleCheck.RetryOwed();
        try
        {
            RaiseChanged();
        }
        catch (Exception ex)
        {
            // The run has ended and its result stands: a subscriber that fails must not keep the game from starting.
            _log.Error("The end of a check of the projects could not be announced.", ex);
        }
    }

    private static string Numbers(CheckOutput output)
    {
        var projects = output.Result.Projects;
        var findings = projects.SelectMany(project => project.Rows).SelectMany(row => row.Findings).ToList();
        return $"{output.Passes} passes, {projects.Count} projects, {projects.Sum(project => project.RowCount)} rows, "
            + $"{findings.Count(finding => finding.Level == CheckLevel.Alert)} alerts, "
            + $"{findings.Count(finding => finding.Level == CheckLevel.Hint)} hints, {output.Result.Problems.Count} source problems";
    }

    private bool HasProjectToCheck()
    {
        var infos = _playsets.ProjectInfos();
        return ActiveOf(infos) is not null
            || _playsets.Selected?.Entries.Any(entry => entry.ProjectId is { } id && infos.Any(info => info.Id == id)) == true;
    }

    // Null while the project is in the list. By id: another project may have its name by now.
    private string? RemovedReason(LaunchProjectInfo project) => _projects.Projects.Any(state => state.Id == project.Id)
        ? null
        : _texts.ProjectCheckProjectRemoved(FindingLines.Safe(project.Name));

    // Null when no project is active or the active one cannot be loaded.
    private LaunchProjectInfo? ActiveOf(IReadOnlyList<LaunchProjectInfo> infos) => infos.FirstOrDefault(info => info.Id == _projects.ActiveId);

    private void OnStateChanged()
    {
        _staleCheck.RetryOwed();
        RaiseChanged();
    }

    private bool CanCompare() => !_runner.IsRunning && _workspace.CanStartOperation;

    private async Task CompareAsync()
    {
        try
        {
            if (Snapshot is not { Result: { } result, Files: { } files })
            {
                return;
            }

            var folders = FoldersOf(result.Projects.Select(project => project.Project));
            var read = ReadFiles;
            var steps = RunSteps;
            var now = await Task.Run(() => read(folders));
            if (steps != RunSteps)
            {
                _staleCheck.Request();
                return;
            }

            // An operation started while the files were read: it may write some of them, and subscribers would take it for the disabled reason.
            if (!CanCompare())
            {
                _staleCheck.Owe();
                return;
            }

            // The active project does not count: activating one only frees the jumps.
            var stale = !now.Equals(files) || !Equals(_playsets.Selected, Snapshot.Playset);
            if (stale != Snapshot.Stale)
            {
                Snapshot = Snapshot with { Stale = stale };
                RaiseChanged();
            }
        }
        catch (Exception ex)
        {
            _log.Error("The comparison of the checked project files failed.", ex);
        }
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    // What the work of a run brings back.
    private sealed record CheckOutput(ProjectCheckResult Result, IReadOnlyList<LoadOrderWarning> Warnings, CheckedFiles Files, int Passes);
}
