using System.ComponentModel;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows.Input;
using TotalWarModTool.Launch;
using TotalWarModTool.Objects;
using TotalWarModTool.ProjectCheck;

namespace TotalWarModTool.App;

/// <summary>
/// The content of the check window, made from what <see cref="ProjectCheckController"/> shows: the result as one flat list. The list is made
/// anew only for another result or language. Everything else, ignoring included, refreshes the entries where they stand, so the reader keeps
/// the place. Values from tables, packs and projects are data and shown with control characters escaped. The view model listens to long-lived
/// objects: the window calls <see cref="Detach"/> when it closes.
/// </summary>
public sealed class ProjectCheckViewModel : ObservableObject
{
    private readonly ProjectCheckController _controller;
    private readonly ProjectsController _projects;
    private readonly AppTexts _texts;
    private readonly RelayCommand _refresh;

    // The result behind Items, and its projects with their entries in Items.
    private ProjectCheckResult? _shown;
    private List<ProjectPart> _parts = [];

    private string _header = string.Empty;
    private string _runText = string.Empty;
    private string _staleText = string.Empty;
    private string? _refreshDisabledReason;

    // How to word the message, not its text, so a language switch translates it again. The answer of a jump that a later click or run has
    // overtaken says nothing.
    private Func<string>? _message;
    private int _clicks;
    private int _runSteps;

    internal ProjectCheckViewModel(ProjectCheckController controller, ProjectsController projects, AppTexts texts)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(texts);
        _controller = controller;
        _projects = projects;
        _texts = texts;
        _refresh = new RelayCommand(async () => await RefreshAsync(), () => _refreshDisabledReason is null);
        _runSteps = controller.RunSteps;
        Update(rebuild: true);

        controller.Changed += OnControllerChanged;
        texts.PropertyChanged += OnTextsChanged;
    }

    /// <summary>The texts of the window.</summary>
    public AppTexts Texts => _texts;

    /// <summary>When and what was checked; empty without a result.</summary>
    public string Header
    {
        get => _header;
        private set => SetProperty(ref _header, value);
    }

    /// <summary>The last run was cancelled or failed, so the result is an earlier one or missing; empty otherwise.</summary>
    public string RunText
    {
        get => _runText;
        private set => SetProperty(ref _runText, value);
    }

    /// <summary>A project file or the playset changed since the check; empty otherwise.</summary>
    public string StaleText
    {
        get => _staleText;
        private set => SetProperty(ref _staleText, value);
    }

    /// <summary>
    /// What was left out, then every project with its rows, then the sources that could not be read. Entries are <see cref="ProjectCheckNote"/>,
    /// <see cref="ProjectCheckProjectHeading"/> and <see cref="ProjectCheckRowItem"/>, which holds its <see cref="ProjectCheckFindingItem"/>s.
    /// </summary>
    public IReadOnlyList<object> Items { get; private set; } = [];

    /// <summary>Why the last jump did not get there, or that ignoring could not be saved; empty otherwise.</summary>
    public string Message => _message?.Invoke() ?? string.Empty;

    public ICommand RefreshCommand => _refresh;

    public string? RefreshDisabledReason
    {
        get => _refreshDisabledReason;
        private set
        {
            if (SetProperty(ref _refreshDisabledReason, value))
            {
                _refresh.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Finds out silently whether the files or the playset changed since the check; the answer is <see cref="StaleText"/>.</summary>
    public void RequestStaleCheck() => _controller.RequestStaleCheck();

    public void Detach()
    {
        _controller.Changed -= OnControllerChanged;
        _texts.PropertyChanged -= OnTextsChanged;
    }

    private void OnControllerChanged(object? sender, EventArgs e)
    {
        // Changed comes for much else; only a run makes the message obsolete.
        if (_runSteps != _controller.RunSteps)
        {
            _runSteps = _controller.RunSteps;
            SetMessage(null);
        }

        Update(rebuild: false);
    }

    private void OnTextsChanged(object? sender, PropertyChangedEventArgs e)
    {
        Update(rebuild: true);
        OnPropertyChanged(nameof(Message));
    }

    private void Update(bool rebuild)
    {
        var snapshot = _controller.Snapshot;
        var result = snapshot?.Result;

        // By reference: two results can be equal, and a new one is sorted anew.
        if (rebuild || !ReferenceEquals(result, _shown))
        {
            _shown = result;
            Build(snapshot);
        }
        else
        {
            foreach (var part in _parts)
            {
                Refresh(part);
            }
        }

        Header = snapshot is null || result is null ? string.Empty : HeaderOf(snapshot, result);
        RunText = snapshot?.Run switch
        {
            ProjectCheckRun.Cancelled => _texts.ProjectCheckRunCancelled,
            ProjectCheckRun.Failed => _texts.ProjectCheckRunFailed,
            _ => string.Empty,
        };
        StaleText = snapshot is { Stale: true } ? _texts.ProjectCheckStale : string.Empty;
        RefreshDisabledReason = _controller.DisabledReason;
    }

    private string HeaderOf(ProjectCheckSnapshot snapshot, ProjectCheckResult result)
    {
        var time = snapshot.CheckedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
        var rows = result.Projects.Sum(project => project.RowCount);
        return snapshot.Playset is { } playset
            ? _texts.ProjectCheckCheckedPlayset(time, FindingLines.Safe(playset.Name), result.Projects.Count, rows)
            : _texts.ProjectCheckCheckedNoPlayset(time, result.Projects.Count, rows);
    }

    private void Build(ProjectCheckSnapshot? snapshot)
    {
        var items = new List<object>();
        var parts = new List<ProjectPart>();
        if (snapshot?.Result is { } result)
        {
            AddLeftOut(items, result, snapshot.MissingActive, snapshot.Warnings);
            foreach (var project in result.Projects)
            {
                parts.Add(AddProject(items, project));
            }

            AddPart(items, _texts.FindingProblems, ProjectCheckNoteKind.Plain,
                result.Problems.Select(problem => FindingLines.ProblemText(problem, _texts)).ToList());
        }

        _parts = parts;
        Items = items;
        OnPropertyChanged(nameof(Items));
    }

    private void AddLeftOut(List<object> items, ProjectCheckResult result, string? missingActive, IReadOnlyList<LoadOrderWarning> warnings)
    {
        var entries = result.MissingEntries.Select(entry =>
            _texts.LaunchEntryProblemText(entry.Problem, FindingLines.Safe(LaunchProjectInfos.EntryName(_projects, entry))));
        IEnumerable<string> active = missingActive is null ? [] : [_texts.LaunchProblemProjectMissing(FindingLines.Safe(missingActive))];
        var mods = warnings.Where(warning => warning.Problem == LoadOrderProblem.ModPackMissing)
            .Select(warning => _texts.LaunchProblemPackMissing(FindingLines.Safe(warning.Name)));
        AddPart(items, _texts.ProjectCheckMissing, ProjectCheckNoteKind.Warning, [.. entries, .. active, .. mods]);
        if (warnings.Any(warning => warning.Problem is LoadOrderProblem.UsedModsMissing or LoadOrderProblem.UsedModsUnreadable))
        {
            items.Add(new ProjectCheckNote(_texts.ObjectsNoticeNoUsedMods, ProjectCheckNoteKind.Warning));
        }
    }

    // A heading with its lines; nothing without a line.
    private static void AddPart(List<object> items, string heading, ProjectCheckNoteKind kind, IReadOnlyList<string> lines)
    {
        if (lines.Count > 0)
        {
            items.Add(new ProjectCheckNote(heading, ProjectCheckNoteKind.Heading));
            items.AddRange(lines.Select(line => new ProjectCheckNote(line, kind)));
        }
    }

    private ProjectPart AddProject(List<object> items, CheckedProject project)
    {
        var jumpReason = _controller.JumpDisabledReason(project.Project);
        var ignoreReason = _controller.IgnoreDisabledReason(project.Project);
        var rows = project.Rows.Select(row => NewRow(project, row, jumpReason, ignoreReason)).OrderBy(row => row.Rank).ToList();
        var part = new ProjectPart(project, new ProjectCheckProjectHeading(), rows);
        UpdateHeading(part);

        items.Add(part.Heading);
        items.AddRange(rows.Where(row => row.Rank != ProjectCheckRank.Hint));
        if (rows.Any(row => row.Rank == ProjectCheckRank.Hint))
        {
            items.Add(new ProjectCheckNote(_texts.ProjectCheckHints, ProjectCheckNoteKind.Heading));
            items.AddRange(rows.Where(row => row.Rank == ProjectCheckRank.Hint));
        }

        if (project.UncheckedReferences > 0)
        {
            items.Add(new ProjectCheckNote(_texts.FindingUnchecked(project.UncheckedReferences), ProjectCheckNoteKind.Muted));
        }

        return part;
    }

    private ProjectCheckRowItem NewRow(CheckedProject project, CheckedRow row, string? jumpReason, string? ignoreReason)
    {
        var findings = row.Findings.Select(finding => new ProjectCheckFindingItem(finding,
            finding.Level == CheckLevel.Alert && _controller.IsIgnored(project.Project.Id, finding.Identity), ignoreReason, _texts,
            item => ToggleIgnored(project.Project, item)));
        return new ProjectCheckRowItem(row, findings, jumpReason, _texts,
            () => ShowInObject(project.Project.Id, row), async () => await ShowInTableAsync(row));
    }

    // Comes with every change of the tool: the reasons once per project, and entries that stay the same raise nothing.
    private void Refresh(ProjectPart part)
    {
        var jumpReason = _controller.JumpDisabledReason(part.Project.Project);
        var ignoreReason = _controller.IgnoreDisabledReason(part.Project.Project);
        foreach (var row in part.Rows)
        {
            row.JumpDisabledReason = jumpReason;
            foreach (var finding in row.Findings.Where(finding => finding.CanIgnore))
            {
                finding.Refresh(_controller.IsIgnored(part.Project.Project.Id, finding.Identity), ignoreReason);
            }
        }

        UpdateHeading(part);
    }

    private void UpdateHeading(ProjectPart part)
    {
        var alerts = part.Rows.SelectMany(row => row.Findings).Where(finding => finding.CanIgnore).ToList();
        var ignored = alerts.Count(finding => finding.IsIgnored);
        var name = FindingLines.Safe(part.Project.Project.Name);
        part.Heading.Text = part.Project.RowCount == 0 ? _texts.ProjectCheckProjectNoRows(name)
            : part.Rows.Count == 0 ? _texts.ProjectCheckProjectNone(name)
            : alerts.Count == 0 ? _texts.ProjectCheckProjectHintsOnly(name)
            : _texts.ProjectCheckProjectCounts(name, alerts.Count - ignored, ignored);
    }

    private async Task RefreshAsync()
    {
        BeginClick();
        await _controller.CheckAsync();
    }

    private void ToggleIgnored(LaunchProjectInfo project, ProjectCheckFindingItem finding)
    {
        BeginClick();

        // The store throws for a protected file.
        if (_controller.IgnoreDisabledReason(project) is null && !_controller.SetIgnored(project.Id, finding.Identity, !finding.IsIgnored))
        {
            SetMessage(() => _texts.ProjectCheckIgnoreNotSaved);
        }
    }

    private void ShowInObject(Guid projectId, CheckedRow row)
    {
        BeginClick();
        _controller.ShowInObject(projectId, row);
    }

    private async Task ShowInTableAsync(CheckedRow row)
    {
        var click = BeginClick();
        var runSteps = _controller.RunSteps;
        var outcome = await _controller.ShowInTableAsync(row);
        if (click != _clicks || runSteps != _controller.RunSteps)
        {
            return;
        }

        // Without a key no row can be selected: the file is open all the same.
        SetMessage(outcome == JumpOutcome.RowNotFound && row.KeyValues.Count == 0
            ? () => _texts.ProjectCheckJumpNoKey
            : () => FindingLines.JumpText(outcome, _texts));
    }

    // Every click makes the message of the one before obsolete.
    private int BeginClick()
    {
        SetMessage(null);
        return ++_clicks;
    }

    private void SetMessage(Func<string>? message)
    {
        _message = message;
        OnPropertyChanged(nameof(Message));
    }

    // Rows in the order of the list.
    private sealed record ProjectPart(CheckedProject Project, ProjectCheckProjectHeading Heading, IReadOnlyList<ProjectCheckRowItem> Rows);
}
