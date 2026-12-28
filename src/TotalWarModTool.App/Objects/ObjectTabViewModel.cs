using System.Windows.Input;
using TotalWarModTool.Editing;
using TotalWarModTool.Objects;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App;

public enum ObjectTabState { Idle, Building, Ready, Cancelled, Failed }

/// <summary>
/// What the controller found out when it tried to jump from the object to its row, or to open a row by its key. None: done, or the open said
/// itself why not. Busy: another operation ran, nothing was tried (only the opens by key report it; an object tab shows no notice for it).
/// </summary>
public enum JumpOutcome { None, SourceGone, RowNotFound, Busy }

/// <summary>
/// The tab of one object: the history of the objects it showed, the state of the build, and the text of the last result. The tab does not build
/// anything itself; the controller sets the handlers and reports the outcome of a build through <see cref="BeginBuild"/>,
/// <see cref="ApplyResult"/>, <see cref="ApplyCancelled"/> and <see cref="ApplyFailed"/>. Text, status and warnings belong to the last result and
/// stay (also while a build runs, after it was cancelled or failed) until the tab moves to another object or a new result comes.
/// </summary>
public sealed partial class ObjectTabViewModel : TabViewModel
{
    public const int MaxHistory = 50;

    private readonly List<ObjectRef> _history;
    private readonly Func<string, string> _translate;
    private readonly RelayCommand _backCommand;
    private readonly RelayCommand _forwardCommand;
    private readonly RelayCommand _refreshCommand;
    private readonly RelayCommand _jumpToRowCommand;
    private readonly RelayCommand _applyCommand;
    private readonly RelayCommand _copyCommand;
    private readonly RelayCommand _discardRestoredCommand;
    private Action<ObjectTabViewModel>? _jumpHandler;
    private int _position;
    private ObjectTabState _state = ObjectTabState.Idle;
    private RowTarget? _rowTarget;
    private int? _pendingBlockLine;
    private bool _rowNotInBlock;
    private ObjectBuildResult? _result;
    private string? _resultLine;
    private Func<ObjectTabViewModel, Task>? _applyHandler;
    private Func<ObjectTabViewModel, Task>? _copyHandler;
    private string _text = string.Empty;
    private string _baselineText = string.Empty;
    private BlockText? _block;
    private (string Text, ObjectChanges Changes)? _checked;
    private readonly Dictionary<ObjectId, string?> _displayNames = [];
    private readonly HashSet<SectionKey> _expandedSections = [];
    private int _headLineLength;
    private bool _hasUnappliedText;
    private bool _keepTextOnBuild;
    private string? _keptText;
    private string _status = string.Empty;
    private string? _warningsText;
    private string? _notice;
    private string? _failedReason;
    private bool _unsavedSource;
    private bool _categoryUnreadable;
    private JumpOutcome _jumpOutcome;
    private CaretPosition? _caret;

    /// <param name="history">The entries so far, at least one.</param>
    /// <param name="position">The index of the one shown. The tab starts Idle.</param>
    /// <param name="translate">A loc key of a section title to its text.</param>
    public ObjectTabViewModel(AppTexts texts, Action<TabViewModel> close, IReadOnlyList<ObjectRef> history, int position, Func<string, string> translate)
        : base(SourceOf(texts, history, position), history[position].ToObjectId().ToString(), texts, close)
    {
        ArgumentNullException.ThrowIfNull(translate);
        _history = [.. history];
        _position = position;
        _translate = translate;
        _backCommand = new RelayCommand(Back, () => _position > 0 && !IsBuilding);
        _forwardCommand = new RelayCommand(Forward, () => _position < _history.Count - 1 && !IsBuilding);
        _refreshCommand = new RelayCommand(Refresh, () => !IsBuilding);
        _jumpToRowCommand = new RelayCommand(() => JumpHandler?.Invoke(this), CanJump);
        _applyCommand = new RelayCommand(Apply, () => _applyHandler is not null && ApplyDisabledReason is null);
        _copyCommand = new RelayCommand(Copy, () => _copyHandler is not null && CopyDisabledReason is null);
        _discardRestoredCommand = new RelayCommand(() => _discardRestoredHandler?.Invoke(this),
            () => _discardRestoredHandler is not null && _hasRestoredText && !IsBuilding);
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IsStale))
            {
                RefreshApplyState();
            }
        };
        _notice = NoticeText();
        ShowCurrent();
    }

    public ObjectRef Current => _history[_position];

    /// <summary>
    /// The first object of the history: the session stores the whole history, so a restored tab has the same key at any position. A history
    /// that grew past <see cref="MaxHistory"/> loses its first entries, and with them the key.
    /// </summary>
    public override string TabKey => TabSource.ObjectPrefix + _history[0].Table + "|" + _history[0].ToObjectId();

    public IReadOnlyList<ObjectRef> History => _history;

    public int Position => _position;

    public ObjectTabState State => _state;

    /// <summary>The last successful build of <see cref="Current"/>; null before the first one and after the tab moved to another object.</summary>
    public ObjectBuildResult? Result => _result;

    /// <summary>"Vanilla + 2 mods + project", plus ", 2 of 3 mods loaded" when a mod pack is missing, plus ", 3 warnings" when there are warnings; empty without a result.</summary>
    public string Status => _status;

    /// <summary>Every warning of the view as "Kind: Name: Detail" lines (data, escaped), for the tool tip of the status; null without warnings.</summary>
    public string? WarningsText => _warningsText;

    /// <summary>The text of the editor. Set by the view on every change; set by the tab when a new result comes or the text is discarded.</summary>
    public string Text
    {
        get => _text;
        set
        {
            if (SetProperty(ref _text, value ?? string.Empty))
            {
                UpdateUnapplied();
                if (_checked is not null)
                {
                    RaiseCheckChanged();
                }
            }
        }
    }

    /// <summary>Where the caret of the editor stands; set by the view after the caret rested (and when the block changed). Null until the view reports.</summary>
    public CaretPosition? Caret => _caret;

    /// <summary>The view reports the caret; PropertyChanged is raised only when it differs from the last one.</summary>
    internal void SetCaret(CaretPosition? value) => SetProperty(ref _caret, value, nameof(Caret));

    /// <summary>A request for the editor of the tab (insert, jump, append); the view that shows the tab performs it.</summary>
    public event EventHandler<EditorRequest>? EditorRequested;

    /// <summary>Asks the editor to insert catalog candidates at the caret; see <see cref="EditorRequest.InsertCandidates"/>.</summary>
    public void RequestInsertCandidates(IReadOnlyList<CandidateInsert> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        EditorRequested?.Invoke(this, new EditorRequest.InsertCandidates(candidates));
    }

    /// <summary>Asks the editor to replace the value of the field at the caret; see <see cref="EditorRequest.ReplaceValue"/>.</summary>
    public void RequestReplaceValue(CaretValueField field, string text)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(text);
        EditorRequested?.Invoke(this, new EditorRequest.ReplaceValue(field, text));
    }

    /// <summary>Asks the editor to put the caret on a line of the block (index into Block.Lines); nothing happens when the line was changed.</summary>
    public void RequestJumpToBlockLine(int blockLineIndex) => EditorRequested?.Invoke(this, new EditorRequest.JumpToBlockLine(blockLineIndex));

    /// <summary>Asks the editor to append a section head (a token of ObjectText.RenderSectionHead) and an empty row line at the end of the text.</summary>
    public void RequestAppendSectionHead(string head)
    {
        ArgumentNullException.ThrowIfNull(head);
        EditorRequested?.Invoke(this, new EditorRequest.AppendSectionHead(head));
    }

    /// <summary>Set by the controller: the reference graph of the stores as they are, never made for the call; null without stores. For the caret section of typed lines.</summary>
    internal Func<ReferenceGraph?>? GraphSource { get; set; }

    /// <summary>Set by the controller: the suggestions and descriptions of the editor over the stores as they are, never made for the call; null without stores. They read tables, so only on a pool thread.</summary>
    internal Func<EditorAssist?>? AssistSource { get; set; }

    /// <summary>Set by the controller: where the editor shows its suggestions; null counts as the suggestion window.</summary>
    internal Func<SuggestionDisplay>? SuggestionDisplaySource { get; set; }

    /// <summary>The text of a section title key (the loc key of a category rule) in the current language; for the trailing of the editor.</summary>
    public string TranslateTitle(string key) => _translate(key);

    /// <summary>
    /// Tells whether the user unfolded the section (index into the view's sections of the current result). The tab remembers a section by its
    /// table and field, so the answer stays right when an apply adds or removes an earlier section; a move to another object forgets it.
    /// </summary>
    public bool IsSectionExpanded(int section) => SectionKeyOf(section) is { } key && _expandedSections.Contains(key);

    /// <summary>Remembers that the section is unfolded or folded again. Set by the view when the user folds or unfolds. Without a result or for an index out of range it does nothing.</summary>
    public void SetSectionExpanded(int section, bool expanded)
    {
        if (SectionKeyOf(section) is { } key)
        {
            _ = expanded ? _expandedSections.Add(key) : _expandedSections.Remove(key);
        }
    }

    // Table and field of the section; the occurrence counts equal pairs before it, in case the same pair is listed twice.
    private SectionKey? SectionKeyOf(int section)
    {
        if (_result?.View.Sections is not { } sections || section < 0 || section >= sections.Count)
        {
            return null;
        }

        var occurrence = 0;
        for (var i = 0; i < section; i++)
        {
            if (sections[i].SourceTable == sections[section].SourceTable && sections[i].FieldName == sections[section].FieldName)
            {
                occurrence++;
            }
        }

        return new SectionKey(sections[section].SourceTable, sections[section].FieldName, occurrence);
    }

    private readonly record struct SectionKey(string Table, string Field, int Occurrence);

    /// <summary>Display name of a link target from the loc table of the last build (data, escaped); null when none or without a built result.</summary>
    public string? DisplayNameOf(ObjectId target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (_state != ObjectTabState.Ready || _result is null)
        {
            return null;
        }

        if (!_displayNames.TryGetValue(target, out var name))
        {
            name = ObjectBuilder.DisplayName(_result.Loc, target) is { } text ? MessageText.EscapeControlCharacters(text) : null;
            _displayNames[target] = name;
        }

        return name;
    }

    /// <summary>The block text of the last result (ObjectText.RenderBlock(...).Text); empty without a result.</summary>
    public string BaselineText => _baselineText;

    /// <summary>The block of the last result, for the views of Plan 3b; null without a result.</summary>
    public BlockText? Block => _block;

    /// <summary>Text differs from <see cref="BaselineText"/> (ordinal). Also what <see cref="IsModified"/> reports: the header shows the mark of unsaved changes.</summary>
    public bool HasUnappliedText => _hasUnappliedText;

    public override bool IsModified => _hasUnappliedText;

    /// <summary>The length of the head line of the text (first line without its line break); 0 without a result. The view makes it read-only.</summary>
    public int HeadLineLength => _headLineLength;

    /// <summary>
    /// What the user must know, one line each, joined with line breaks: the state (Idle, Building, Cancelled, Failed), object not found, unsaved
    /// source, root pack added, used_mods.txt missing, category file unreadable, row source gone, row not found, row target not in the block.
    /// Null when there is nothing.
    /// </summary>
    public string? Notice => _notice;

    /// <summary>Position &gt; 0 and no build running.</summary>
    public ICommand BackCommand => _backCommand;

    /// <summary>Position before the last entry and no build running.</summary>
    public ICommand ForwardCommand => _forwardCommand;

    /// <summary>Builds the current object again; no build running.</summary>
    public ICommand RefreshCommand => _refreshCommand;

    /// <summary>Ready, the object has a row, and the controller can jump.</summary>
    public ICommand JumpToRowCommand => _jumpToRowCommand;

    /// <summary>Writes the text into the project (ObjectApplyController through ApplyHandler). Enabled when ApplyDisabledReason is null.</summary>
    public ICommand ApplyCommand => _applyCommand;

    /// <summary>
    /// Why <see cref="ApplyCommand"/> is disabled, the first that applies: the environment (no active project, another operation runs), the root
    /// pack is not in the load order, the tab is not Ready, the tab is stale, the question about a restored text is open, the text has errors, the text
    /// equals the baseline. Null when it can run.
    /// </summary>
    public string? ApplyDisabledReason
    {
        get
        {
            if (WriteDisabledReason() is { } reason)
            {
                return reason;
            }

            if (_restoredBase is not null)
            {
                return Texts.RecoveryQuestionOpen;
            }

            if (ErrorCount > 0)
            {
                return Texts.ObjectsApplyErrors(ErrorCount);
            }

            return _hasUnappliedText && !IsDiffEmpty ? null : Texts.ObjectsApplyNoChanges;
        }
    }

    /// <summary>Writes a copy of the object under a new key (ObjectApplyController through CopyHandler). Enabled when CopyDisabledReason is null.</summary>
    public ICommand CopyCommand => _copyCommand;

    /// <summary>
    /// Why <see cref="CopyCommand"/> is disabled, the first that applies: the environment (as for Apply), the root pack is not in the load order,
    /// the tab is not Ready, the tab is stale, the object has no root row, the object has not exactly one key value. Unapplied text is no reason:
    /// the handler asks first. Null when it can run.
    /// </summary>
    public string? CopyDisabledReason
    {
        get
        {
            if (WriteDisabledReason() is { } reason)
            {
                return reason;
            }

            if (_result?.View.Root is null)
            {
                return Texts.ObjectsCopyAsNoRoot;
            }

            return Current.KeyValues.Count == 1 ? null : Texts.ObjectsCopyAsCompositeKey;
        }
    }

    /// <summary>The tool tip of the copy button: the reason it is disabled, else its name.</summary>
    public string CopyToolTip => CopyDisabledReason ?? Texts.ObjectsCopyAs;

    /// <summary>Set by the controller: runs "Copy as". Without it the command is disabled.</summary>
    internal Func<ObjectTabViewModel, Task>? CopyHandler
    {
        get => _copyHandler;
        set
        {
            _copyHandler = value;
            _copyCommand.RaiseCanExecuteChanged();
        }
    }

    // The reasons that Apply and "Copy as" share, in this order: the environment, the root pack not in the load order, not Ready, stale.
    private string? WriteDisabledReason()
    {
        if (ApplyEnvironmentReason?.Invoke() is { } environment)
        {
            return environment;
        }

        if (_result is { } result && result.Order.Warnings.Any(warning => warning.Problem == LoadOrderProblem.RootPackAdded))
        {
            return Texts.ObjectsApplyRootPackNotInOrder;
        }

        if (_state != ObjectTabState.Ready || _result is null)
        {
            return Texts.ObjectsApplyNotReady;
        }

        return IsStale ? Texts.ObjectsApplyStale : null;
    }

    /// <summary>Set by the controller: parses the current text against the result and diffs it without reference checks; null without stores.</summary>
    internal Func<ObjectTabViewModel, ObjectChanges?>? CheckHandler { get; set; }

    /// <summary>
    /// The diagnostics of the last check of the current text; empty when the text changed since, after a new result, or without a check. A check
    /// result belongs to the text it was computed for.
    /// </summary>
    public IReadOnlyList<BlockDiagnostic> Diagnostics => CurrentCheck?.Diagnostics ?? [];

    /// <summary>Errors among <see cref="Diagnostics"/>.</summary>
    public int ErrorCount => Diagnostics.Count(d => d.Severity == DiagnosticSeverity.Error);

    /// <summary>True when the last check of the current text found no error and no change to write.</summary>
    public bool IsDiffEmpty => CurrentCheck is { } changes && !changes.HasErrors && changes.IsEmpty;

    private ObjectChanges? CurrentCheck => _checked is { } current && string.Equals(current.Text, _text, StringComparison.Ordinal) ? current.Changes : null;

    /// <summary>
    /// Runs the check for the current text now (the view calls it after the debounce, the apply before it starts). No-op without a result or a
    /// handler or while the schema is stale.
    /// </summary>
    public void Check()
    {
        if (_result is null || CheckHandler is not { } handler)
        {
            return;
        }

        // The schema changed since the build: a check would compare the old block with the new schema. The result goes, the apply says "stale".
        if (IsSchemaStale)
        {
            if (_checked is not null)
            {
                _checked = null;
                RaiseCheckChanged();
            }

            return;
        }

        _checked = handler(this) is { } changes ? (_text, changes) : null;
        RaiseCheckChanged();
    }

    /// <summary>The tool tip of the apply button: the reason it is disabled, else its name with the key.</summary>
    public string ApplyToolTip => ApplyDisabledReason ?? Texts.ObjectsApply + " (" + Texts.ObjectsApplyGesture + ")";

    /// <summary>The result line of the last apply ("3 rows in 2 files changed, 1 file created: db\x_tables\flo.tsv"); null until an apply, cleared by a move to another object.</summary>
    public string? ResultLine => _resultLine;

    /// <summary>Set by the controller: whether a project is active and usable, and whether an operation runs. Asked by <see cref="ApplyDisabledReason"/>.</summary>
    internal Func<string?>? ApplyEnvironmentReason { get; set; }

    /// <summary>Set by the controller: runs the apply. Without it the command is disabled.</summary>
    internal Func<ObjectTabViewModel, Task>? ApplyHandler
    {
        get => _applyHandler;
        set
        {
            _applyHandler = value;
            _applyCommand.RaiseCanExecuteChanged();
        }
    }

    /// <summary>Set by the controller: asked before Back, Forward and a link navigation while there is unapplied text; true lets the tab move on (the text was applied or discarded). Refresh keeps the text instead.</summary>
    internal Func<ObjectTabViewModel, Task<bool>>? LeaveHandler { get; set; }

    /// <summary>Set by the controller: builds the current object and reports through <c>BeginBuild</c> and the <c>Apply</c> methods. Without it the tab stays as it is.</summary>
    internal Action<ObjectTabViewModel>? BuildHandler { get; set; }

    /// <summary>Set by the controller: opens the target in a new tab (from, target, newTab).</summary>
    internal Action<ObjectTabViewModel, ObjectRef, bool>? OpenHandler { get; set; }

    /// <summary>Set by the controller: selects the row of the object in the table tab it came from.</summary>
    internal Action<ObjectTabViewModel>? JumpHandler
    {
        get => _jumpHandler;
        set
        {
            _jumpHandler = value;
            _jumpToRowCommand.RaiseCanExecuteChanged();
        }
    }

    protected override string PackStaleText => Texts.ObjectsStale;

    private bool IsBuilding => _state == ObjectTabState.Building;

    /// <summary>Sets <see cref="Text"/> back to <see cref="BaselineText"/>; a build that runs does not bring the text back.</summary>
    public void DiscardText()
    {
        _keptText = null;
        Text = _baselineText;
        SettleText();
    }

    /// <summary>
    /// A link: the target replaces the forward part of the history (or opens a new tab) and is built. The target keeps the
    /// <see cref="ObjectRef.RootPackPath"/> of <see cref="Current"/>.
    /// </summary>
    public void NavigateTo(ObjectId target, bool newTab)
    {
        ArgumentNullException.ThrowIfNull(target);
        var entry = new ObjectRef(target.Table, target.KeyValues, Current.RootPackPath);
        if (newTab)
        {
            OpenHandler?.Invoke(this, entry, true);
            return;
        }

        if (HasTextToAskAbout)
        {
            NavigateAfterLeave(entry);
            return;
        }

        Navigate(entry);
    }

    /// <summary>
    /// The build started. The lines stay until the result comes; a build from Refresh, and any build while the text is waiting, keeps unapplied text
    /// for the result.
    /// </summary>
    public void BeginBuild()
    {
        _keptText = _keepTextOnBuild || IsTextWaiting ? _text : null;
        _keepTextOnBuild = false;
        _failedReason = null;
        _rowNotInBlock = false;
        SetState(ObjectTabState.Building);
    }

    /// <summary>
    /// The build delivered <paramref name="result"/>: it is rendered, the expanded sections, the notice of a jump and the pack and schema marks
    /// are forgotten. Text kept by <see cref="BeginBuild"/> comes back as unapplied text over the new baseline. A row target is used here: its section is
    /// unfolded and its line waits for the view (<see cref="TakePendingBlockLine"/>). A listener that throws does not cost the kept text.
    /// </summary>
    public void ApplyResult(ObjectBuildResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var kept = _keptText;
        _keptText = null;
        _result = result;
        _failedReason = null;
        _jumpOutcome = JumpOutcome.None;
        OnPropertyChanged(nameof(Result));
        _state = ObjectTabState.Ready;
        OnPropertyChanged(nameof(State));
        var block = ObjectText.RenderBlock(result.View, result.Category);
        // Before the block is set: the view reads the fold state and the pending line when it rebuilds.
        UseRowTarget(result.View, block);
        try
        {
            SetBlock(block);
        }
        finally
        {
            // The block replaces the text: until it is back it exists nowhere else, and a tab that looks unchanged loses its backup.
            if (kept is not null)
            {
                PutBack(kept);
            }
        }

        SetProperty(ref _warningsText, WarningsOf(result), nameof(WarningsText));
        ClearStale();
        RefreshDerived();
    }

    /// <summary>The row the next build shall put the caret on. Used by one build and gone after it, whatever its outcome.</summary>
    internal void SetRowTarget(RowTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        _rowTarget = target;
    }

    /// <summary>The block line the view shall jump to; returns it once.</summary>
    internal int? TakePendingBlockLine()
    {
        var line = _pendingBlockLine;
        _pendingBlockLine = null;
        return line;
    }

    // Also without a target: what an earlier build left (a line nobody took, the notice) does not belong to this one.
    private void UseRowTarget(ObjectView view, BlockText block)
    {
        var target = _rowTarget;
        _rowTarget = null;
        var found = target is null ? null : ObjectText.LineOf(view, block, target.Row, target.Field);
        _pendingBlockLine = found?.Line;
        _rowNotInBlock = target is not null && found is null;
        if (found?.Section is { } section)
        {
            SetSectionExpanded(section, true);
        }
    }

    /// <summary>The build was cancelled. The old lines stay.</summary>
    public void ApplyCancelled()
    {
        _keptText = null;
        _rowTarget = null;
        SetState(ObjectTabState.Cancelled);
    }

    /// <summary>The build failed. <paramref name="reason"/> null: the general text; else the given text (for example that no game is set).</summary>
    public void ApplyFailed(string? reason = null)
    {
        _keptText = null;
        _rowTarget = null;
        _failedReason = reason;
        SetState(ObjectTabState.Failed);
    }

    /// <summary>The tab the object was opened from has unsaved changes, so the view shows the saved state.</summary>
    public void SetUnsavedSource(bool unsaved)
    {
        _unsavedSource = unsaved;
        RefreshNotice();
    }

    /// <summary>The category file of the table could not be read, so the default layout is used.</summary>
    public void SetCategoryProblem(bool unreadable)
    {
        _categoryUnreadable = unreadable;
        RefreshNotice();
    }

    /// <summary>The outcome of the last jump to the row; it is forgotten with the next result.</summary>
    public void SetJumpNotice(JumpOutcome outcome)
    {
        _jumpOutcome = outcome;
        RefreshNotice();
    }

    /// <summary>
    /// The controller reports the result of an apply or a copy: the result line is set (counts, created files, warnings, the notes of a copy) and
    /// shown until the tab moves to another object. notes: the copy notes to name ("not copied: 3 rows in technologies"); HiddenSection is never named.
    /// </summary>
    public void SetApplyResult(WriteSummary summary, IReadOnlyList<string> createdFiles, int warnings, IReadOnlyList<CopyNote>? notes = null)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(createdFiles);
        var line = Texts.ObjectsApplyResultChanged(summary.RowsSet + summary.RowsInserted + summary.RowsDeleted, summary.FilesChanged);
        if (summary.TextsSet + summary.TextsInserted > 0)
        {
            line += ", " + Texts.ObjectsApplyResultTexts(summary.TextsSet + summary.TextsInserted);
        }

        if (summary.FilesCreated + summary.Copies > 0)
        {
            line += ", " + Texts.ObjectsApplyResultCreated(summary.FilesCreated + summary.Copies,
                string.Join(", ", createdFiles.Select(MessageText.EscapeControlCharacters)));
        }

        if (warnings > 0)
        {
            line += ", " + Texts.ObjectsApplyResultWarnings(warnings);
        }

        foreach (var note in notes ?? [])
        {
            var table = MessageText.EscapeControlCharacters(note.Table);
            switch (note.Kind)
            {
                case CopyNoteKind.ForeignKeyRows:
                    line += ", " + Texts.ObjectsCopyAsNoteForeign(note.Count, table);
                    break;
                case CopyNoteKind.DepthExceeded:
                    line += ", " + Texts.ObjectsCopyAsNoteDepth(note.Count, table);
                    break;
                case CopyNoteKind.NoChain:
                    line += ", " + Texts.ObjectsCopyAsNoteNoChain;
                    break;
            }
        }

        SetProperty(ref _resultLine, line, nameof(ResultLine));
    }

    /// <summary>
    /// The controller says that the apply environment changed (project, runner): the reasons and the commands of Apply and "Copy as" ask again.
    /// The tab itself calls it for every change of the state or of the restored text, so "Discard restored text" asks again here too.
    /// </summary>
    public void RefreshApplyState()
    {
        OnPropertyChanged(nameof(ApplyDisabledReason));
        OnPropertyChanged(nameof(ApplyToolTip));
        _applyCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(CopyDisabledReason));
        OnPropertyChanged(nameof(CopyToolTip));
        _copyCommand.RaiseCanExecuteChanged();
        _discardRestoredCommand.RaiseCanExecuteChanged();
    }

    protected override void RefreshTexts() => RefreshDerived();

    protected override void OnDispose()
    {
        SettleText();
        base.OnDispose();
    }

    private static TabSource SourceOf(AppTexts texts, IReadOnlyList<ObjectRef> history, int position)
    {
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(history);
        if (history.Count == 0 || position < 0 || position >= history.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(position), "The history needs an entry at the position.");
        }

        return TabSource.ForObject(history[position].Table, texts.ObjectsTabSourceName);
    }

    // The commands ask the LeaveHandler first when there is unapplied text; async void because a command cannot be awaited, and without a question
    // everything below runs synchronously.
    private async void Back()
    {
        if (_position > 0 && !IsBuilding && await CanLeaveAsync() && !HasTextToAskAbout && _position > 0 && !IsBuilding)
        {
            MoveTo(_position - 1);
        }
    }

    private async void Forward()
    {
        if (_position < _history.Count - 1 && !IsBuilding && await CanLeaveAsync() && !HasTextToAskAbout && _position < _history.Count - 1 && !IsBuilding)
        {
            MoveTo(_position + 1);
        }
    }

    // Refresh does not ask: unapplied text survives the rebuild as unapplied text over the new baseline (the apply preview then shows the
    // difference to the fresh sources). The build handler reaches BeginBuild before its first await, so a build that did not start keeps nothing.
    private void Refresh()
    {
        if (IsBuilding)
        {
            return;
        }

        _keepTextOnBuild = _hasUnappliedText;
        BuildHandler?.Invoke(this);
        _keepTextOnBuild = false;
    }

    private async void Apply()
    {
        if (_applyHandler is { } handler)
        {
            await handler(this);
        }
    }

    private async void Copy()
    {
        if (_copyHandler is { } handler)
        {
            await handler(this);
        }
    }

    private async void NavigateAfterLeave(ObjectRef entry)
    {
        if (await CanLeaveAsync() && !HasTextToAskAbout)
        {
            Navigate(entry);
        }
    }

    private async Task<bool> CanLeaveAsync() => !HasTextToAskAbout || await LeaveHandler!(this);

    // Asked again directly before the tab moves on: after the answer a few awaits pass, and a backed up text may have been restored meanwhile.
    private bool HasTextToAskAbout => _hasUnappliedText && LeaveHandler is not null;

    private void Navigate(ObjectRef entry)
    {
        _history.RemoveRange(_position + 1, _history.Count - _position - 1);
        _history.Add(entry);
        if (_history.Count > MaxHistory)
        {
            _history.RemoveRange(0, _history.Count - MaxHistory);
        }

        MoveTo(_history.Count - 1);
    }

    /// <summary>
    /// Shows another entry: what the old object showed, its stale marks and the flags of its source tab are dropped, then the controller builds.
    /// </summary>
    private void MoveTo(int position)
    {
        _position = position;
        ShowCurrent();
        _result = null;
        _keptText = null;
        _rowTarget = null;
        _pendingBlockLine = null;
        _rowNotInBlock = false;
        _failedReason = null;
        _jumpOutcome = JumpOutcome.None;
        _unsavedSource = false;
        _categoryUnreadable = false;
        _resultLine = null;
        _state = ObjectTabState.Idle;
        _status = string.Empty;
        _warningsText = null;
        _expandedSections.Clear();
        ClearRestored();
        SetBlock(null);
        OnPropertyChanged(nameof(Position));
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(History));
        OnPropertyChanged(nameof(Result));
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(ResultLine));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(WarningsText));
        ClearStale();
        RefreshNotice();
        RaiseCommands();
        // Before the build starts: a listener sees the new object, not yet building.
        TextSettled?.Invoke(this, EventArgs.Empty);
        BuildHandler?.Invoke(this);
    }

    private void ShowCurrent()
    {
        var key = MessageText.EscapeControlCharacters(Current.DisplayKey);
        Title = key;
        ToolTip = MessageText.EscapeControlCharacters(ObjectText.ShortTableName(Current.Table)) + ": " + key;
    }

    private void SetState(ObjectTabState state)
    {
        _state = state;
        OnPropertyChanged(nameof(State));
        RefreshNotice();
        RaiseCommands();
    }

    // The block of a new result (or none): baseline, head line and the editor text follow it; typed text of the old result is dropped.
    private void SetBlock(BlockText? block)
    {
        _block = block;
        _displayNames.Clear();
        if (_checked is not null)
        {
            _checked = null;
            RaiseCheckChanged();
        }

        OnPropertyChanged(nameof(Block));
        var baseline = block?.Text ?? string.Empty;
        if (SetProperty(ref _baselineText, baseline, nameof(BaselineText)))
        {
            UpdateUnapplied();
        }

        var lineEnd = baseline.IndexOf('\n');
        SetProperty(ref _headLineLength, lineEnd < 0 ? baseline.Length : lineEnd, nameof(HeadLineLength));
        Text = baseline;
    }

    private void PutBack(string kept)
    {
        try
        {
            Text = kept;
        }
        finally
        {
            UpdateUnapplied();                  // the setter does not get there when a listener of the text throws
        }
    }

    private void RaiseCheckChanged()
    {
        OnPropertyChanged(nameof(Diagnostics));
        OnPropertyChanged(nameof(ErrorCount));
        OnPropertyChanged(nameof(IsDiffEmpty));
        RefreshApplyState();
    }

    private void UpdateUnapplied()
    {
        if (SetProperty(ref _hasUnappliedText, !string.Equals(_text, _baselineText, StringComparison.Ordinal), nameof(HasUnappliedText)))
        {
            OnPropertyChanged(nameof(IsModified));
        }

        RefreshApplyState();
    }

    private void RefreshDerived()
    {
        SetProperty(ref _status, StatusText(), nameof(Status));
        RefreshNotice();
        RaiseCommands();
    }

    private void RefreshNotice() => SetProperty(ref _notice, NoticeText(), nameof(Notice));

    private void RaiseCommands()
    {
        _backCommand.RaiseCanExecuteChanged();
        _forwardCommand.RaiseCanExecuteChanged();
        _refreshCommand.RaiseCanExecuteChanged();
        _jumpToRowCommand.RaiseCanExecuteChanged();
        RefreshApplyState();
    }

    private bool CanJump() => _state == ObjectTabState.Ready && _result?.View.Root is not null && _jumpHandler is not null;

    private string StatusText()
    {
        if (_result is null)
        {
            return string.Empty;
        }

        var text = LoadOrderStatusText.Of(_result.Order, Texts);
        var warnings = _result.View.Warnings.Count;
        return warnings > 0 ? text + ", " + Texts.ObjectsStatusWarnings(warnings) : text;
    }

    private static string? WarningsOf(ObjectBuildResult result)
    {
        if (result.View.Warnings.Count == 0)
        {
            return null;
        }

        return string.Join(Environment.NewLine, result.View.Warnings.Select(warning => MessageText.EscapeControlCharacters(
            warning.Name is null ? warning.Kind + ": " + warning.Detail : warning.Kind + ": " + warning.Name + ": " + warning.Detail)));
    }

    private string? NoticeText()
    {
        var lines = new List<string>();
        switch (_state)
        {
            case ObjectTabState.Idle:
                lines.Add(Texts.ObjectsStateIdle);
                break;
            case ObjectTabState.Building:
                lines.Add(Texts.ObjectsStateBuilding);
                break;
            case ObjectTabState.Cancelled:
                lines.Add(Texts.ObjectsStateCancelled);
                break;
            case ObjectTabState.Failed:
                lines.Add(_failedReason ?? Texts.ObjectsStateFailed);
                break;
        }

        if (_result is { } result && result.View.Warnings.Any(warning => warning.Kind == ObjectWarningKind.RootNotFound))
        {
            lines.Add(Texts.ObjectsNotFound);
        }

        if (_unsavedSource)
        {
            lines.Add(Texts.ObjectsNoticeUnsavedSource);
        }

        if (_result is not null)
        {
            var problems = _result.Order.Warnings.Select(warning => warning.Problem).ToHashSet();
            if (problems.Contains(LoadOrderProblem.RootPackAdded))
            {
                lines.Add(Texts.ObjectsNoticeRootPackAdded);
            }

            if (problems.Contains(LoadOrderProblem.UsedModsMissing) || problems.Contains(LoadOrderProblem.UsedModsUnreadable))
            {
                lines.Add(Texts.ObjectsNoticeNoUsedMods);
            }
        }

        if (_categoryUnreadable)
        {
            lines.Add(Texts.ObjectsNoticeCategoryUnreadable);
        }

        switch (_jumpOutcome)
        {
            case JumpOutcome.SourceGone:
                lines.Add(Texts.ObjectsNoticeRowSourceGone);
                break;
            case JumpOutcome.RowNotFound:
                lines.Add(Texts.ObjectsNoticeRowNotFound);
                break;
        }

        if (_rowNotInBlock)
        {
            lines.Add(Texts.ObjectsNoticeRowNotInBlock);
        }

        return lines.Count == 0 ? null : string.Join(Environment.NewLine, lines);
    }
}
