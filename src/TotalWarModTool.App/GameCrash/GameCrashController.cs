using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using TotalWarModTool.GameCrash;
using TotalWarModTool.Logging;
using TotalWarModTool.Objects;
using TotalWarModTool.Operations;
using TotalWarModTool.Projects;
using TotalWarModTool.Settings;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App;

/// <summary>
/// The crash report of the game in the app: reads it silently in the background and says what the badge of its entries shows; on the user's
/// request resolves it, keeps what the window shows and jumps to the row. Lives on the UI thread; reads run on pool threads. One per game
/// profile. Writes nothing but the stamp of the seen report into the game settings.
/// </summary>
internal sealed class GameCrashController
{
    private readonly WorkspaceController _workspace;
    private readonly ProjectsController? _projects;
    private readonly ObjectsController _objects;
    private readonly GameSettings _gameSettings;
    private readonly IOperationRunner _runner;
    private readonly Func<Task<BuildChainState?>> _chainState;
    private readonly IAppLog _log;
    private readonly AppTexts _texts;

    // The reports that could not be used and are logged already: each one once, not at every check.
    private readonly HashSet<(ReportReadStatus, ReportStamp?)> _warned = [];

    // What the triggers of a check saw last.
    private PackCatalogResult? _seenCatalog;
    private (Guid? Active, (Guid Id, InstalledPack Pack)[] Records) _seenInstalls;

    // While an operation runs or the workspace is busy the badge stays as it is and the check is owed.
    private readonly SilentCheck _check;

    // Counted up when the run of a resolve starts and when it ends: a silent check that overlapped one read a state that may no longer hold.
    private int _resolveSteps;

    public GameCrashController(WorkspaceController workspace, ProjectsController? projects, ObjectsController objects, GameSettings gameSettings,
        IOperationRunner runner, string userRoamingFolder, Func<Task<BuildChainState?>> chainState, IAppLog log, AppTexts texts)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(gameSettings);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentException.ThrowIfNullOrEmpty(userRoamingFolder);
        ArgumentNullException.ThrowIfNull(chainState);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(texts);
        _workspace = workspace;
        _projects = projects;
        _objects = objects;
        _gameSettings = gameSettings;
        _runner = runner;
        _chainState = chainState;
        _log = log;
        _texts = texts;
        _check = new SilentCheck(CanCheck, CheckOnceAsync);
        ReportPath = workspace.Profile?.CrashReport?.ReportPath(userRoamingFolder);
        _seenCatalog = workspace.Catalog;
        _seenInstalls = Installs();

        workspace.Changed += (_, _) => OnWorkspaceChanged();
        objects.Changed += (_, _) => OnOperationStateChanged();
        if (projects is not null)
        {
            projects.Changed += (_, _) => OnProjectsChanged();
            projects.OperationStateChanged += (_, _) => OnOperationStateChanged();
        }
    }

    /// <summary>The profile names a crash report.</summary>
    public bool IsOffered => ReportPath is not null;

    /// <summary>Null when not offered.</summary>
    public string? ReportPath { get; }

    public int Badge { get; private set; }

    /// <summary>What the window shows; null before the first resolve.</summary>
    public GameCrashSnapshot? Snapshot { get; private set; }

    /// <summary>The silent check read a report other than the one shown.</summary>
    public bool NewerReport { get; private set; }

    /// <summary>Why the tool cannot run now (no game, no schema, an operation runs); null when it can.</summary>
    public string? DisabledReason => _objects.EnvironmentReason();

    /// <summary>Goes up when the run of a resolve starts and again when it ends, however it ends.</summary>
    internal int ResolveSteps => _resolveSteps;

    /// <summary>Sets what the window shows, for states a test cannot produce with a real run.</summary>
    internal void SetSnapshotForTest(GameCrashSnapshot snapshot, bool newerReport = false)
    {
        Snapshot = snapshot;
        NewerReport = newerReport;
        RaiseChanged();
    }

    /// <summary>Badge, DisabledReason, Snapshot or NewerReport may have changed. Raised on the UI thread.</summary>
    public event EventHandler? Changed;

    /// <summary>The read of the report, on a pool thread; a test replaces it to count, hold or fail a check.</summary>
    internal Func<string, OrderCapture, Func<ReportStamp?, bool>, GameCrashStatus> Check { get; set; } = GameCrashCheck.Run;

    /// <summary>Starts the silent check; a check asked for while one runs runs once after it. Never throws.</summary>
    public void RequestCheck() => _check.Request();

    /// <summary>The check started last; for tests.</summary>
    internal Task CheckAsync() => _check.Current;

    /// <summary>Reads and resolves the report under the progress window. Does nothing while DisabledReason is set.</summary>
    public async Task ResolveAsync()
    {
        if (ReportPath is not { } path || DisabledReason is not null
            || _objects.CaptureOrderContext() is not { } capture || _objects.EnsureStores() is not { } stores)
        {
            return;
        }

        var otherProjectPacks = OtherProjectPacks();
        var requiredFields = _objects.RequiredFields;
        var categoryTables = _objects.CategoryTables;
        var watch = Stopwatch.StartNew();
        OperationOutcome<Resolution> outcome;
        _resolveSteps++;
        try
        {
            outcome = await _runner.RunAsync(_texts.GameCrashOperation, (_, ct) =>
            {
                var read = BadModsReportFile.Read(path);
                if (read is not { Status: ReportReadStatus.Ok, Report: { } report })
                {
                    return new Resolution(read, null, false);
                }

                ct.ThrowIfCancellationRequested();
                var request = new CrashResolveRequest(report, capture.Order(), capture.OwnPackNames, capture.OrderWithPack, otherProjectPacks,
                    requiredFields, categoryTables);
                var result = CrashReportResolver.Resolve(request, stores.Tables, stores.Graph, ct);
                return new Resolution(read, result, GameCrashCheck.IsOutdated(read, result.Order, capture));
            });
        }
        catch (Exception ex) when (IsEdgeFailure(ex))
        {
            // The runner itself failed, not the work: shown like a failed run.
            _log.Error("Resolving the crash report of the game failed.", ex);
            outcome = new OperationOutcome<Resolution>(OperationStatus.Failed, null, ex);
        }
        finally
        {
            _resolveSteps++;
        }

        Show(path, outcome, watch.ElapsedMilliseconds);
        if (outcome.Status == OperationStatus.Completed && outcome.Value!.Result is { Source.Kind: SourceKind.Project } shown)
        {
            await FlagChangedProjectAsync(shown);
        }
    }

    /// <summary>Opens the file of the named source at the row.</summary>
    public Task<JumpOutcome> ShowInTableAsync(ResolvedRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return _objects.OpenRowOfSourceAsync(row.Row.Provenance.Source, row.Row.Provenance.EntryPath, row.RowId.KeyValues);
    }

    /// <summary>Opens the object target of a row of the shown result, with the caret on the row and on the field of its first broken value.</summary>
    public void ShowInObject(ResolvedRow row, ObjectId target)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(target);
        var rootPack = Snapshot?.Result is { PackAdded: true, Source: { } source } ? source.Path : null;
        var field = row.Findings.FirstOrDefault(finding => finding.Kind is RowFindingKind.ReferenceNotFound or RowFindingKind.RequiredValueEmpty)?.Field;
        _objects.OpenObjectAt(new ObjectRef(target.Table, target.KeyValues, rootPack), new RowTarget(row.RowId, field));
    }

    // The pack names of the projects that are not active, to their names; the first project of a name keeps it.
    private Dictionary<string, string> OtherProjectPacks()
    {
        var packs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var project in _projects?.Projects ?? [])
        {
            if (project.Id == _projects!.ActiveId)
            {
                continue;
            }

            if (project.Project is { } mod)
            {
                packs.TryAdd(mod.PackName, project.DisplayName);
            }

            if (project.Installed is { } installed)
            {
                packs.TryAdd(installed.FileName, project.DisplayName);
            }
        }

        return packs;
    }

    // Takes over the end of a run: snapshot, seen stamp and badge change together.
    private void Show(string path, OperationOutcome<Resolution> outcome, long milliseconds)
    {
        var run = outcome.Status switch
        {
            OperationStatus.Completed => GameCrashRun.Done,
            OperationStatus.Cancelled => GameCrashRun.Cancelled,
            _ => GameCrashRun.Failed,
        };
        var value = run == GameCrashRun.Done ? outcome.Value : null;
        if (value is not null)
        {
            Snapshot = new GameCrashSnapshot(path, value.Read, value.Result, value.Outdated, value.Outdated, false, run);
            if (value.Read.Status == ReportReadStatus.Ok)
            {
                _gameSettings.SeenCrashReport = GameCrashCheck.StampOf(value.Read);
            }

            // Seen or not readable: either way there is nothing to announce.
            Badge = 0;
            NewerReport = false;
        }
        else
        {
            Snapshot = Snapshot is { } previous ? previous with { Run = run } : new GameCrashSnapshot(path, null, null, false, false, false, run);
        }

        // Nothing from the report but state and numbers.
        var rows = value?.Result?.Rows ?? [];
        _log.Info($"Crash report: run {run}, report {value?.Read.Status.ToString() ?? "-"}, result {value?.Result?.State.ToString() ?? "-"}, "
            + $"{rows.Count} rows, {rows.Sum(row => row.Findings.Count)} findings, {milliseconds} ms.");

        _check.RetryOwed();
        RaiseChanged();
    }

    // Asked after the result is shown; a later run may have replaced it meanwhile.
    private async Task FlagChangedProjectAsync(CrashResolveResult shown)
    {
        try
        {
            if (await _chainState() is { AllDone: false } && Snapshot is { } snapshot && ReferenceEquals(snapshot.Result, shown))
            {
                Snapshot = snapshot with { ProjectChanged = true };
                RaiseChanged();
            }
        }
        catch (Exception ex)
        {
            _log.Error("The build state of the project could not be read for the crash report.", ex);
        }
    }

    // workspace.Changed comes with every silent run of the workspace too; only a new catalog starts a check.
    private void OnWorkspaceChanged()
    {
        if (!ReferenceEquals(_seenCatalog, _workspace.Catalog))
        {
            _seenCatalog = _workspace.Catalog;
            RequestCheck();
        }

        OnOperationStateChanged();
    }

    // Installing and uninstalling end in projects.Changed, like much else. Any project counts, the report may name its pack; so does the
    // active project, which is part of the load order.
    private void OnProjectsChanged()
    {
        var installs = Installs();
        if (installs.Active != _seenInstalls.Active || !installs.Records.SequenceEqual(_seenInstalls.Records))
        {
            _seenInstalls = installs;
            RequestCheck();
        }

        _check.RetryOwed();
    }

    private (Guid? Active, (Guid Id, InstalledPack Pack)[] Records) Installs() => (_projects?.ActiveId,
        _projects?.Projects.Where(project => project.Installed is not null).Select(project => (project.Id, project.Installed!)).ToArray() ?? []);

    private void OnOperationStateChanged()
    {
        _check.RetryOwed();
        RaiseChanged();
    }

    private bool CanCheck() => !_runner.IsRunning && _workspace.CanStartOperation;

    private async Task CheckOnceAsync()
    {
        try
        {
            if (ReportPath is not { } path)
            {
                return;
            }

            if (_objects.CaptureOrderContext() is not { } capture)
            {
                SetBadge(0);
                return;
            }

            // Outdated is wanted for a report that may get a badge and for the one the window shows.
            var seen = _gameSettings.SeenCrashReport;
            var shown = Snapshot?.Read is { } shownRead ? GameCrashCheck.StampOf(shownRead) : null;
            var check = Check;
            var resolveSteps = _resolveSteps;
            var status = await Task.Run(() => check(path, capture, stamp => stamp != seen || stamp == shown));

            if (resolveSteps != _resolveSteps)
            {
                _check.Request();
                return;
            }

            // An operation started while the file was read: subscribers would take it for the disabled reason, and nothing says when it ends.
            if (!CanCheck())
            {
                _check.Owe();
                return;
            }

            Warn(status);
            Take(status);
        }
        catch (Exception ex)
        {
            _log.Error("The silent check of the crash report failed.", ex);
            SetBadge(0);
        }
    }

    // What a silent check read: the badge, and for the shown report whether it is outdated now or a newer one is there.
    private void Take(GameCrashStatus status)
    {
        // The seen report as it is now: it may have been marked while the file was read.
        var badge = GameCrashCheck.BadgeOf(status, _gameSettings.SeenCrashReport);
        var snapshot = Snapshot;
        var newer = NewerReport;
        if (snapshot?.Read is { } shown && status.Read.Status == ReportReadStatus.Ok)
        {
            newer = status.Stamp != GameCrashCheck.StampOf(shown);
            if (!newer)
            {
                snapshot = snapshot with { Outdated = status.Outdated };
            }
        }

        if (badge != Badge || newer != NewerReport || snapshot != Snapshot)
        {
            Badge = badge;
            NewerReport = newer;
            Snapshot = snapshot;
            RaiseChanged();
        }
    }

    private void Warn(GameCrashStatus status)
    {
        var read = status.Read;
        if (read.Status is ReportReadStatus.Unreadable or ReportReadStatus.TooLarge or ReportReadStatus.NotAReport
            && _warned.Add((read.Status, status.Stamp)))
        {
            _log.Warn($"The crash report of the game cannot be used ({read.Status}): {DisplayText.Safe(read.Detail ?? string.Empty)}");
        }
    }

    private void SetBadge(int badge)
    {
        if (badge != Badge)
        {
            Badge = badge;
            RaiseChanged();
        }
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private static bool IsEdgeFailure(Exception ex) =>
        ex is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException or Win32Exception;

    // What the run of a resolve found.
    private sealed record Resolution(ReportReadResult Read, CrashResolveResult? Result, bool Outdated);
}
