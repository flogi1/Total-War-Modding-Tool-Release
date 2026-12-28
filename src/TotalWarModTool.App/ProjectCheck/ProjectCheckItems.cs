using System.Windows.Input;
using TotalWarModTool.Objects;
using TotalWarModTool.ProjectCheck;

namespace TotalWarModTool.App;

// The entries of the list in the check window. The view model makes them once for a result and then only refreshes them in place.

/// <summary>Plain: a source that could not be read. Heading: over a part of the list. Muted: what was not checked. Warning: what was left out.</summary>
public enum ProjectCheckNoteKind { Plain, Heading, Muted, Warning }

/// <summary>One line of text. Equal notes can occur several times in the list.</summary>
public sealed record ProjectCheckNote(string Text, ProjectCheckNoteKind Kind);

/// <summary>The name of a project with what was found in it.</summary>
public sealed class ProjectCheckProjectHeading : ObservableObject
{
    private string _text = string.Empty;

    internal ProjectCheckProjectHeading()
    {
    }

    public string Text
    {
        get => _text;
        internal set => SetProperty(ref _text, value);
    }
}

/// <summary>A row with its findings, those that are open first, then the ignored ones and the hints.</summary>
public sealed class ProjectCheckRowItem : ObservableObject
{
    private readonly RelayCommand _showInObject;
    private readonly RelayCommand _showInTable;
    private string? _jumpDisabledReason;

    /// <param name="findings">In the order of the row.</param>
    internal ProjectCheckRowItem(CheckedRow row, IEnumerable<ProjectCheckFindingItem> findings, string? jumpDisabledReason, AppTexts texts,
        Action showInObject, Action showInTable)
    {
        Table = FindingLines.ShortTable(row.Table);
        Key = FindingLines.Safe(row.KeyValues.Count == 0 ? row.Row.Provenance.EntryPath : new ObjectId(row.Table, row.KeyValues).DisplayKey);
        Findings = findings.OrderBy(finding => finding.Rank).ToList();
        SingleAlert = Findings is [{ CanIgnore: true } only] ? only : null;
        foreach (var finding in Findings)
        {
            finding.HasOwnButton = finding.CanIgnore && SingleAlert is null;
        }

        ObjectLabel = row.ObjectTargets.Count == 0 ? string.Empty : FindingLines.TargetLabel(row.ObjectTargets[0], texts);
        _jumpDisabledReason = jumpDisabledReason;
        _showInObject = new RelayCommand(showInObject, () => _jumpDisabledReason is null);
        _showInTable = new RelayCommand(showInTable, () => _jumpDisabledReason is null);
    }

    /// <summary>The short name of the table.</summary>
    public string Table { get; }

    /// <summary>The key values; the file of the row for a table without a key.</summary>
    public string Key { get; }

    public IReadOnlyList<ProjectCheckFindingItem> Findings { get; }

    /// <summary>The finding whose button stands beside the jumps; null when the row has several, because the line would not say which one is meant.</summary>
    public ProjectCheckFindingItem? SingleAlert { get; }

    /// <summary>Empty when no object shows the row; then there is no button.</summary>
    public string ObjectLabel { get; }

    public ICommand ShowInObjectCommand => _showInObject;

    public ICommand ShowInTableCommand => _showInTable;

    /// <summary>Why the row cannot be shown; null when it can.</summary>
    public string? JumpDisabledReason
    {
        get => _jumpDisabledReason;
        internal set
        {
            if (SetProperty(ref _jumpDisabledReason, value))
            {
                _showInObject.RaiseCanExecuteChanged();
                _showInTable.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>The first rank among its findings: a row with an open alert is open whatever else is in it.</summary>
    internal ProjectCheckRank Rank => Findings.Min(finding => finding.Rank);
}

/// <summary>One finding of a row, with the button that ignores it.</summary>
public sealed class ProjectCheckFindingItem : ObservableObject
{
    private readonly AppTexts _texts;
    private readonly RelayCommand _ignore;
    private bool _isIgnored;
    private string? _ignoreDisabledReason;

    /// <param name="toggle">Ignores the finding or counts it again.</param>
    internal ProjectCheckFindingItem(CheckFinding finding, bool isIgnored, string? ignoreDisabledReason, AppTexts texts,
        Action<ProjectCheckFindingItem> toggle)
    {
        _texts = texts;
        Identity = finding.Identity;
        Line = FindingLines.Of(finding.Finding, texts);
        CanIgnore = finding.Level == CheckLevel.Alert;
        _ignore = new RelayCommand(() => toggle(this), () => CanIgnore && _ignoreDisabledReason is null);
        Refresh(isIgnored, ignoreDisabledReason);
    }

    public FindingLine Line { get; }

    public bool IsIgnored => _isIgnored;

    /// <summary>True for an alert; a hint has no button.</summary>
    public bool CanIgnore { get; }

    /// <summary>True when the button stands at the finding and not beside the jumps of its row.</summary>
    public bool HasOwnButton { get; internal set; }

    /// <summary>What the button does next.</summary>
    public string IgnoreLabel => _isIgnored ? _texts.ProjectCheckUnignore : _texts.ProjectCheckIgnore;

    public ICommand IgnoreCommand => _ignore;

    /// <summary>Why the finding cannot be ignored; null when it can, and for a hint.</summary>
    public string? IgnoreDisabledReason => _ignoreDisabledReason;

    internal FindingIdentity Identity { get; }

    internal ProjectCheckRank Rank => !CanIgnore ? ProjectCheckRank.Hint : _isIgnored ? ProjectCheckRank.Ignored : ProjectCheckRank.Open;

    /// <summary>Takes over what may have changed. A hint is never ignored, although it may have been one as an alert.</summary>
    internal void Refresh(bool isIgnored, string? ignoreDisabledReason)
    {
        if (!CanIgnore)
        {
            return;
        }

        if (SetProperty(ref _isIgnored, isIgnored, nameof(IsIgnored)))
        {
            OnPropertyChanged(nameof(IgnoreLabel));
        }

        if (SetProperty(ref _ignoreDisabledReason, ignoreDisabledReason, nameof(IgnoreDisabledReason)))
        {
            _ignore.RaiseCanExecuteChanged();
        }
    }
}

/// <summary>The order in the list.</summary>
internal enum ProjectCheckRank { Open, Ignored, Hint }
