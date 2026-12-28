using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using TotalWarModTool.GameCrash;
using TotalWarModTool.Objects;

namespace TotalWarModTool.App;

/// <summary>
/// The texts of the crash report window, made from what <see cref="GameCrashController"/> shows. Everything is computed again whenever the
/// controller or the language changes; values from the report and from tables are data and shown with control characters escaped. The view
/// model listens to long-lived objects: the window calls <see cref="Detach"/> when it closes.
/// </summary>
public sealed class GameCrashViewModel : ObservableObject
{
    private readonly GameCrashController _controller;
    private readonly AppTexts _texts;
    private readonly RelayCommand _refresh;

    // The outcome of the last jump, not its text, so a language switch translates it again. A jump that ends after a later jump or a
    // later run says nothing.
    private JumpOutcome _jump;
    private int _jumps;
    private int _resolveSteps;

    internal GameCrashViewModel(GameCrashController controller, AppTexts texts)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(texts);
        _controller = controller;
        _texts = texts;
        _refresh = new RelayCommand(async () => await controller.ResolveAsync(), () => controller.DisabledReason is null);
        _resolveSteps = controller.ResolveSteps;
        Recompute();

        controller.Changed += OnControllerChanged;
        texts.PropertyChanged += OnTextsChanged;
    }

    /// <summary>The texts of the window.</summary>
    public AppTexts Texts => _texts;

    /// <summary>When the report was written; empty without a readable report.</summary>
    public string Header { get; private set; } = string.Empty;

    /// <summary>The load order the report was checked against; empty without a result.</summary>
    public string OrderText { get; private set; } = string.Empty;

    public IReadOnlyList<string> Hints { get; private set; } = [];

    /// <summary>The report was read, so there is something the game reports.</summary>
    public bool HasReported { get; private set; }

    public string ReportedPack { get; private set; } = string.Empty;

    public string ReportedTable { get; private set; } = string.Empty;

    public string ReportedRow { get; private set; } = string.Empty;

    /// <summary>The packs the report names; empty unless it names no row. Can be long, so the view wraps or scrolls it.</summary>
    public string BadModsText { get; private set; } = string.Empty;

    /// <summary>What happened instead of finding the row; empty when the row was found.</summary>
    public string StateText { get; private set; } = string.Empty;

    public IReadOnlyList<GameCrashRowViewModel> Rows { get; private set; } = [];

    public IReadOnlyList<string> Problems { get; private set; } = [];

    /// <summary>The text of the report, line by line as it was read.</summary>
    public string RawText { get; private set; } = string.Empty;

    public ICommand RefreshCommand => _refresh;

    public string? RefreshDisabledReason => _controller.DisabledReason;

    /// <summary>Why the last "show in table" did not get there; empty otherwise.</summary>
    public string JumpMessage => FindingLines.JumpText(_jump, _texts);

    public void Detach()
    {
        _controller.Changed -= OnControllerChanged;
        _texts.PropertyChanged -= OnTextsChanged;
    }

    private void OnControllerChanged(object? sender, EventArgs e)
    {
        // Changed comes for much else; only a run of a resolve makes the message of a jump obsolete.
        if (_resolveSteps != _controller.ResolveSteps)
        {
            _resolveSteps = _controller.ResolveSteps;
            _jump = JumpOutcome.None;
        }

        Update();
    }

    private void OnTextsChanged(object? sender, PropertyChangedEventArgs e) => Update();

    private void Update()
    {
        Recompute();
        OnPropertyChanged(string.Empty);
        _refresh.RaiseCanExecuteChanged();
    }

    private void Recompute()
    {
        var snapshot = _controller.Snapshot;
        var read = snapshot?.Read;
        var report = read?.Report;
        var result = snapshot?.Result;

        Header = read is { Status: ReportReadStatus.Ok, Fingerprint: { } file }
            ? _texts.GameCrashReportTime(file.LastWriteTimeUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture))
            : string.Empty;
        OrderText = result is null ? string.Empty : _texts.GameCrashCheckedAgainst(LoadOrderStatusText.Of(result.Order, _texts));
        Hints = snapshot is null ? [] : HintsOf(snapshot);
        HasReported = report is not null;
        ReportedPack = ReportedPackOf(report, result);
        ReportedTable = FindingLines.ShortTable(report?.Table);
        ReportedRow = FindingLines.Safe(report?.Record);
        BadModsText = report is { NamesRow: false, BadMods.Count: > 0 }
            ? _texts.GameCrashBadMods(string.Join(", ", report.BadMods.Select(FindingLines.Safe)))
            : string.Empty;
        StateText = snapshot is null ? string.Empty : StateTextOf(snapshot);
        Rows = result?.Rows.Select(row => new GameCrashRowViewModel(row, _texts, ShowInTableAsync, ShowInObject)).ToList() ?? [];
        Problems = result?.Problems.Select(problem => FindingLines.ProblemText(problem, _texts)).ToList() ?? [];
        // Escaped line by line: the line breaks of the file stay.
        RawText = report is null
            ? string.Empty
            : string.Join('\n', report.RawText.Split('\n').Select(line => FindingLines.Safe(line.EndsWith('\r') ? line[..^1] : line)));
    }

    private List<string> HintsOf(GameCrashSnapshot snapshot)
    {
        var hints = new List<string>();
        if (_controller.NewerReport)
        {
            hints.Add(_texts.GameCrashHintNewer);
        }

        if (snapshot.Outdated)
        {
            hints.Add(_texts.GameCrashHintOutdated);
        }
        else if (snapshot.ProjectChanged)
        {
            // Not for an outdated report: after an install it would contradict that hint.
            hints.Add(_texts.GameCrashHintProjectChanged);
        }

        if (snapshot.Result is { } result)
        {
            if (result.OtherProjectName is { } project)
            {
                hints.Add(_texts.GameCrashHintOtherProject(FindingLines.Safe(project)));
            }

            if (result.PackAdded)
            {
                hints.Add(_texts.GameCrashHintPackAdded);
            }

            if (result.KeyUncertain)
            {
                hints.Add(_texts.GameCrashHintKeyUncertain);
            }
        }

        return hints;
    }

    private string StateTextOf(GameCrashSnapshot snapshot)
    {
        if (snapshot.Run == GameCrashRun.Failed)
        {
            return _texts.GameCrashStateFailed;
        }

        // After a cancelled run the earlier result stays; only a first run has nothing else to say.
        if (snapshot.Read is not { } read)
        {
            return snapshot.Run == GameCrashRun.Cancelled ? _texts.GameCrashStateCancelled : string.Empty;
        }

        if (snapshot.Result is not { } result)
        {
            return _texts.GameCrashReadStatusText(read.Status, FindingLines.Safe(snapshot.ReportPath));
        }

        return result.State switch
        {
            CrashResolveState.NoRow => _texts.GameCrashStateNoRow,
            CrashResolveState.PackNotFound => _texts.GameCrashStatePackNotFound(FindingLines.Safe(result.Report.PackFile)),
            CrashResolveState.TableNotInSchema => _texts.GameCrashStateTableNotInSchema(FindingLines.ShortTable(result.Report.Table)),
            CrashResolveState.RowNotFound => RowNotFoundText(snapshot, result),
            _ => string.Empty,
        };
    }

    // "Probably fixed" only when every source was read, the key is certain and something had changed at the lookup: with the data the game
    // crashed on, a row that is not found means the lookup of the tool disagrees with the game.
    private string RowNotFoundText(GameCrashSnapshot snapshot, CrashResolveResult result) =>
        result.NotFoundReason == RowNotFoundReason.TableWithoutKey ? _texts.GameCrashStateTableWithoutKey
        : result.Problems.Count > 0 || result.KeyUncertain || !(snapshot.OutdatedWhenResolved || snapshot.ProjectChanged)
            ? _texts.GameCrashStateRowNotFoundUnsure
        : result.Source?.Kind == SourceKind.Project ? _texts.GameCrashStateRowNotFoundProject
        : _texts.GameCrashStateRowNotFoundPack;

    private string ReportedPackOf(BadModsReport? report, CrashResolveResult? result)
    {
        var pack = FindingLines.Safe(report?.PackFile);
        return result?.Source is { Kind: SourceKind.Project } source ? _texts.GameCrashReportedProject(pack, FindingLines.Safe(source.Name)) : pack;
    }

    private async Task ShowInTableAsync(ResolvedRow row)
    {
        var jump = ++_jumps;
        var resolveSteps = _controller.ResolveSteps;
        SetJump(JumpOutcome.None);
        var outcome = await _controller.ShowInTableAsync(row);
        if (jump == _jumps && resolveSteps == _controller.ResolveSteps)
        {
            SetJump(outcome);
        }
    }

    private void ShowInObject(ResolvedRow row, ObjectId target)
    {
        _jumps++;
        SetJump(JumpOutcome.None);
        _controller.ShowInObject(row, target);
    }

    private void SetJump(JumpOutcome outcome)
    {
        _jump = outcome;
        OnPropertyChanged(nameof(JumpMessage));
    }
}

/// <summary>One row the report may mean, with what the check finds in it and where it can be shown.</summary>
public sealed class GameCrashRowViewModel
{
    internal GameCrashRowViewModel(ResolvedRow row, AppTexts texts, Func<ResolvedRow, Task> showInTable, Action<ResolvedRow, ObjectId> showInObject)
    {
        var hints = new List<string>();
        if (row.OverriddenBy is { } later)
        {
            hints.Add(texts.GameCrashHintOverridden(FindingLines.Safe(later.Name)));
        }

        if (row.KeyUncertain)
        {
            hints.Add(texts.GameCrashHintKeyUncertain);
        }

        Hints = hints;
        var open = row.Findings.Count(finding => finding.Kind == RowFindingKind.ReferenceUnchecked);
        Findings = row.Findings.Where(finding => finding.Kind != RowFindingKind.ReferenceUnchecked)
            .Select(finding => FindingLines.Of(finding, texts)).ToList();
        UncheckedText = open > 0 ? texts.FindingUnchecked(open) : string.Empty;
        NoFindingsText = row.Findings.Count == 0 ? texts.GameCrashNoFindings : string.Empty;
        Targets = row.ObjectTargets.Select(target => new GameCrashTarget(
            FindingLines.TargetLabel(target, texts),
            new RelayCommand(() => showInObject(row, target)))).ToList();
        ShowInTableCommand = new RelayCommand(async () => await showInTable(row));
    }

    /// <summary>A later source overrides the row; the key is uncertain.</summary>
    public IReadOnlyList<string> Hints { get; }

    public IReadOnlyList<FindingLine> Findings { get; }

    /// <summary>How many references could not be checked; empty when all were.</summary>
    public string UncheckedText { get; }

    /// <summary>Says that the check finds nothing; empty when there is a finding or an unchecked reference.</summary>
    public string NoFindingsText { get; }

    public IReadOnlyList<GameCrashTarget> Targets { get; }

    public ICommand ShowInTableCommand { get; }
}

/// <summary>One object that shows the row.</summary>
public sealed record GameCrashTarget(string Label, ICommand Command);
