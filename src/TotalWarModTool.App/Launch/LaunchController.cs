using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TotalWarModTool.GameProfiles;
using TotalWarModTool.Launch;
using TotalWarModTool.Logging;
using TotalWarModTool.Operations;
using TotalWarModTool.Projects;
using TotalWarModTool.Settings;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App;

/// <summary>The step of the game start at which a run stopped; <see cref="None"/> when the game was started.</summary>
public enum LaunchStep { None, Plan, Build, StartPack, Launch }

/// <summary>
/// The value of the "Start game" operation. <see cref="Builds"/> has every project that went through <see cref="ProjectBuildStep.Run"/>,
/// the failed one last. <see cref="StartPack"/> and <see cref="Launch"/> are null when the run stopped before them.
/// </summary>
public sealed record LaunchRun(LaunchPlan Plan, IReadOnlyList<(LaunchProjectInfo Project, BuildStepRun Run)> Builds, StartPackResult? StartPack,
    LaunchResult? Launch, LaunchStep FailedAt);

/// <summary>
/// What a start attempt ended with, for the UI. <see cref="Message"/> is the finished text for the status bar or a dialog. <see cref="Warning"/>
/// says that the project list could not be saved after an install (as <see cref="BuildReport.Warning"/>). <see cref="FailedBuild"/> is the
/// report of the project whose build stopped the start, for its problem list.
/// </summary>
public sealed record LaunchOutcomeReport(bool Started, string? Message, string? Warning, BuildReport? FailedBuild);

/// <summary>
/// Starts the game with the selected playset: pre-check, plan, a fresh build and install of every project of the playset, the start pack
/// for the launch options, the mod list and the game process, all in one run of the operation runner. Lives on the UI thread; the work of
/// the run only calls the libraries.
/// </summary>
public sealed class LaunchController
{
    // A playset or project name in a title or a message shows at most this many characters, as in the projects controller.
    private const int MaxNameChars = 100;

    private readonly WorkspaceController _workspace;
    private readonly ProjectsController? _projects;
    private readonly PlaysetsController _playsets;
    private readonly GlobalSettings _settings;
    private readonly IOperationRunner _runner;
    private readonly IProcessRunner _processRunner;
    private readonly string _launchFolder;
    private readonly IAppLog _log;
    private readonly AppTexts _texts;
    private readonly TimeProvider _time;

    /// <param name="projects">The projects of the game; null when there is no game profile.</param>
    /// <param name="launchFolder">The folder the start pack is written to (<see cref="AppPaths.LaunchDirectory"/>).</param>
    public LaunchController(WorkspaceController workspace, ProjectsController? projects, PlaysetsController playsets, GlobalSettings settings,
        IOperationRunner runner, IProcessRunner processRunner, string launchFolder, IAppLog log, AppTexts texts, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(playsets);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(processRunner);
        ArgumentException.ThrowIfNullOrEmpty(launchFolder);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(time);

        _workspace = workspace;
        _projects = projects;
        _playsets = playsets;
        _settings = settings;
        _runner = runner;
        _processRunner = processRunner;
        _launchFolder = launchFolder;
        _log = log;
        _texts = texts;
        _time = time;

        workspace.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        playsets.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        if (projects is not null)
        {
            projects.OperationStateChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Asked before the run with the ids of the projects of the playset; false stops the start (the question has told the user). Null: no
    /// question. The composition root sets the save-before-build question of the documents.
    /// </summary>
    public Func<IReadOnlyList<Guid>, Task<bool>>? ConfirmSaveBefore { get; set; }

    /// <summary>Asked before anything is built, only for a playset with projects. Null: no check. The composition root sets it.</summary>
    public Func<Playset, PackCatalogResult, Task<StartCheckResult>>? CheckBefore { get; set; }

    /// <summary>
    /// The UI text that says why the game cannot be started now; null when it can. It does not depend on the content of the playset: missing
    /// entries are named when the start is tried.
    /// </summary>
    public string? DisabledReason =>
        _workspace.Location is null ? _texts.LaunchNoGame
        : _workspace.Profile?.Launch is null ? _texts.LaunchNoLaunchProfile
        : _playsets.Selected is null ? _texts.LaunchNoPlaysetSelected
        : !_workspace.CanStartOperation ? _texts.ProjectBusy
        : null;

    /// <summary><see cref="DisabledReason"/> may have another answer.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Starts the game with the selected playset. Null when the save question was answered with no, the check before the start stopped it,
    /// nothing can be started right now, or the runner has reported a failure itself; otherwise the report of what happened. The project list
    /// is brought in line with every project that was installed, also when the run stopped later or was cancelled.
    /// </summary>
    public async Task<LaunchOutcomeReport?> StartAsync()
    {
        if (DisabledReason is { } reason)
        {
            return Refused(reason);
        }

        var playset = _playsets.Selected!;
        var profile = _workspace.Profile!.Launch!;
        var installPath = _workspace.Location!.InstallPath;

        // The catalog is null until the first load of the game has ended, or after a failed load.
        if (_workspace.Catalog is not { } catalog)
        {
            return Refused(_texts.LaunchNoGame);
        }

        if (ConfirmSaveBefore is { } confirm)
        {
            var projectIds = playset.Entries
                .Where(entry => entry.Kind == PlaysetEntryKind.Project && entry.ProjectId is not null)
                .Select(entry => entry.ProjectId!.Value)
                .Distinct()
                .ToList();
            if (!await confirm(projectIds))
            {
                return null;
            }
        }

        if (PreCheckReason(profile) is { } notReady)
        {
            return Refused(notReady);
        }

        // Pure, so it runs here on the UI thread: a playset with missing entries never opens the progress window.
        var options = new LaunchOptions(_settings.ScriptLogging, _settings.SkipIntroMovies);
        var plan = LaunchPlanner.Compute(new LaunchRequest(playset, catalog, _playsets.ProjectInfos(), options, _launchFolder));
        if (plan.Problems.Count > 0)
        {
            return Refused(MissingText(plan.Problems
                .Select(problem => (problem.Problem, LaunchProjectInfos.EntryName(_projects, problem))).ToList()));
        }

        var requests = new List<(LaunchProjectInfo Project, BuildStepRequest Request)>();
        if (plan.ProjectsToBuild.Count > 0)
        {
            if (_projects is not null && (_projects.BuildDisabledReason ?? _projects.InstallDisabledReason) is { } noBuild)
            {
                return Refused(noBuild);
            }

            var missing = new List<(LaunchEntryProblem, string)>();
            foreach (var project in plan.ProjectsToBuild)
            {
                if (_projects?.BuildStepRequestFor(project.Id, install: true) is { } request)
                {
                    requests.Add((project, request));
                }
                else
                {
                    missing.Add((LaunchEntryProblem.ProjectMissing, project.Name));
                }
            }

            if (missing.Count > 0)
            {
                return Refused(MissingText(missing));
            }
        }

        if (!_workspace.CanStartOperation)
        {
            return null;
        }

        string? checkNote = null;
        if (plan.ProjectsToBuild.Count > 0 && CheckBefore is { } check)
        {
            var (decision, note) = await check(playset, catalog);
            switch (decision)
            {
                case StartCheckDecision.Stop:
                    return null;
                case StartCheckDecision.Cancelled:
                    return Refused(_texts.LaunchCancelled);
            }

            // A reload can have started while the check or its question was open. Said aloud: the user has just chosen to start.
            if (!_workspace.CanStartOperation)
            {
                return Refused(_texts.ProjectBusy);
            }

            // The question can stay open for any time: the game may have been started by hand meanwhile, or Steam closed.
            if (PreCheckReason(profile) is { } noLongerReady)
            {
                return Refused(noLongerReady);
            }

            checkNote = note;
        }

        // Filled by the work as each build step ends, and read here after the run: a cancel ends the run without a value, but the projects
        // that were installed before it must still reach the project list. The await of the run orders the writes before the reads.
        var builds = new List<(LaunchProjectInfo Project, BuildStepRun Run)>();
        var processRunner = _processRunner;
        var launchFolder = _launchFolder;
        var time = _time;
        var outcome = await _runner.RunAsync(_texts.OperationStartGame(Shown(playset.Name)),
            (progress, ct) => Work(plan, requests, builds, profile, options, launchFolder, installPath, processRunner, time, progress, ct));

        var reports = builds.Select(build => _projects!.ApplyBuildStepRun(build.Project.Id, build.Run, install: true)).ToList();
        var warning = Join([.. reports.Select(report => report.Warning)]);

        if (outcome.Value is not { } run)
        {
            return outcome.Status == OperationStatus.Cancelled ? new LaunchOutcomeReport(false, _texts.LaunchCancelled, warning, null) : null;
        }

        switch (run.FailedAt)
        {
            case LaunchStep.Build:
            {
                var failed = reports[^1];
                return new LaunchOutcomeReport(false, Join(_texts.LaunchBuildFailed(Shown(builds[^1].Project.Name)), failed.Message), warning, failed);
            }

            case LaunchStep.StartPack:
                _log.Warn($"The start pack was not written, the game was not started: {MessageText.EscapeControlCharacters(run.StartPack!.Detail ?? string.Empty)}");
                return new LaunchOutcomeReport(false, MessageText.WithDetail(_texts.LaunchStartPackFailed, ShownDetail(run.StartPack.Detail)), warning, null);

            case LaunchStep.Launch:
                _log.Warn($"The game was not started ({run.Launch!.Outcome}): {MessageText.EscapeControlCharacters(run.Launch.Detail ?? run.Launch.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? string.Empty)}");
                return new LaunchOutcomeReport(false, _texts.LaunchOutcomeText(run.Launch.Outcome, LaunchDetail(run.Launch, installPath, profile)), warning, null);
        }

        var fallback = run.Launch!.ModListFileName == GameLauncher.FallbackModListFileName ? _texts.LaunchFallbackModList : null;
        if (fallback is not null)
        {
            _log.Warn($"{GameLauncher.ModListFileName} in \"{MessageText.EscapeControlCharacters(installPath)}\" could not be replaced; the mod list was written as {GameLauncher.FallbackModListFileName}.");
        }

        return new LaunchOutcomeReport(true, Join(_texts.LaunchStarted(Shown(playset.Name)), fallback, checkNote), warning, null);
    }

    // Why the processes that run now forbid a start (no Steam, or the game runs already); null when they do not.
    private string? PreCheckReason(LaunchProfile profile) => GameLauncher.PreCheck(_processRunner, profile) switch
    {
        LaunchPreCheck.SteamNotRunning => _texts.LaunchSteamNotRunning,
        LaunchPreCheck.GameRunning => _texts.LaunchGameRunning,
        _ => null,
    };

    // The work of the run, on a pool thread: library calls only, no state of the controller. Every build step is added to builds as soon
    // as it ends (see StartAsync). A cancel inside a build step or before the game start ends the run with an OperationCanceledException.
    private static LaunchRun Work(LaunchPlan plan, IReadOnlyList<(LaunchProjectInfo Project, BuildStepRequest Request)> requests,
        List<(LaunchProjectInfo Project, BuildStepRun Run)> builds, LaunchProfile profile, LaunchOptions options, string launchFolder,
        string installPath, IProcessRunner processRunner, TimeProvider time, IProgress<OperationProgress> progress, CancellationToken ct)
    {
        for (var index = 0; index < requests.Count; index++)
        {
            var (project, request) = requests[index];

            // The progress window shows "1 / 2" and the name of the project from this report. The build step gets a progress that drops its
            // own reports (bytes written, the pack being installed), which would replace that line at once.
            progress.Report(new OperationProgress(index + 1, requests.Count, project.Name));
            var run = ProjectBuildStep.Run(request, DroppedProgress.Instance, ct);
            builds.Add((project, run));
            if (run.Written is null || run.Written.Outcome != BuildOutcome.Built || run.Install is not { Installed: { Problem: InstallProblem.None } })
            {
                return new LaunchRun(plan, [.. builds], null, null, LaunchStep.Build);
            }
        }

        var startPack = StartPack.Write(launchFolder, profile, options, time.GetUtcNow(), ct);
        if (startPack.Outcome == StartPackOutcome.WriteFailed)
        {
            return new LaunchRun(plan, [.. builds], startPack, null, LaunchStep.StartPack);
        }

        // The last moment a cancel may stop the run: the game start itself cannot be cancelled.
        ct.ThrowIfCancellationRequested();
        var launched = GameLauncher.Launch(installPath, profile, plan.ModList!, processRunner);
        return new LaunchRun(plan, [.. builds], startPack, launched, launched.Outcome == LaunchOutcome.Started ? LaunchStep.None : LaunchStep.Launch);
    }

    // The detail of a failed start as the outcome text shows it: the path of a missing executable, the exit code, or the error text.
    private string? LaunchDetail(LaunchResult result, string installPath, LaunchProfile profile) => result.Outcome switch
    {
        LaunchOutcome.ExecutableMissing => Shown(Path.Combine(installPath, profile.Executable), int.MaxValue),
        LaunchOutcome.ExitedEarly => result.ExitCode?.ToString(CultureInfo.InvariantCulture),
        _ => ShownDetail(result.Detail),
    };

    // The first line names how many entries are missing, then one line per entry with its problem.
    private string MissingText(IReadOnlyList<(LaunchEntryProblem Problem, string Name)> problems) =>
        Join([_texts.LaunchMissingEntries(problems.Count), .. problems.Select(p => _texts.LaunchEntryProblemText(p.Problem, Shown(p.Name)))])!;

    private static LaunchOutcomeReport Refused(string message) => new(false, message, null, null);

    // Foreign text (a name, a path, a technical detail) as the UI shows it: escaped and cut with the marker of the current language.
    private string Shown(string text, int maxChars = MaxNameChars) => DisplayText.Safe(text, maxChars, " (" + _texts.TextShortened + ")");

    private string? ShownDetail(string? detail) => string.IsNullOrEmpty(detail) ? null : Shown(detail, 300);

    // Swallows the reports of a build step during the launch; stateless, so one instance serves every run.
    private sealed class DroppedProgress : IProgress<OperationProgress>
    {
        public static readonly DroppedProgress Instance = new();

        public void Report(OperationProgress value)
        {
        }
    }

    // Joins the non-empty parts on separate lines, as the projects controller does; null when there is nothing to say.
    private static string? Join(params string?[] parts)
    {
        var present = parts.Where(part => !string.IsNullOrEmpty(part)).ToList();
        return present.Count == 0 ? null : string.Join("\n", present);
    }
}
