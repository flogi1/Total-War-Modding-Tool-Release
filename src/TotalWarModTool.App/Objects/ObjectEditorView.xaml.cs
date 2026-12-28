using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Rendering;
using TotalWarModTool.Objects;

namespace TotalWarModTool.App;

/// <summary>
/// The AvalonEdit editor of an object tab. DataContext is the <see cref="ObjectTabViewModel"/>. Pure view wiring: the text goes in both
/// directions, the head line is read-only, the editor has no undo of its own.
/// </summary>
public sealed partial class ObjectEditorView : UserControl
{
    /// <summary>How long the text must rest before the check runs.</summary>
    internal static readonly TimeSpan CheckDelay = TimeSpan.FromMilliseconds(300);

    /// <summary>How long the caret must rest before the tab hears where it stands.</summary>
    internal static readonly TimeSpan CaretDelay = TimeSpan.FromMilliseconds(150);

    private readonly DispatcherTimer _checkTimer;
    private readonly DispatcherTimer _caretTimer;
    private readonly TextSegmentCollection<TextSegment> _readOnlySegments;
    private ObjectTabViewModel? _tab;
    private BlockLineMap? _map;
    private readonly DiagnosticRenderer _diagnostics;
    private readonly FoldingManager _foldings;
    private bool _updatingFoldings;
    private readonly ToolTip _hoverToolTip = new();
    private CancellationTokenSource? _hoverCts;
    private int _hoverNumber;
    private bool _settingText;

    public ObjectEditorView()
    {
        InitializeComponent();
        _readOnlySegments = new TextSegmentCollection<TextSegment>(Editor.Document);
        Editor.TextArea.ReadOnlySectionProvider = new TextSegmentReadOnlySectionProvider<TextSegment>(_readOnlySegments);
        Editor.TextArea.SetResourceReference(TextArea.SelectionBrushProperty, "Theme.Selection");

        // Ctrl+Z and Ctrl+Y belong to the global history, which the main window binds: the editor must not take them.
        Editor.Document.UndoStack.SizeLimit = 0;
        foreach (var binding in Editor.TextArea.CommandBindings.Cast<CommandBinding>()
                     .Where(binding => binding.Command == ApplicationCommands.Undo || binding.Command == ApplicationCommands.Redo).ToList())
        {
            Editor.TextArea.CommandBindings.Remove(binding);
        }

        foreach (var binding in Editor.TextArea.InputBindings.Cast<InputBinding>()
                     .Where(binding => binding.Command == ApplicationCommands.Undo || binding.Command == ApplicationCommands.Redo).ToList())
        {
            Editor.TextArea.InputBindings.Remove(binding);
        }

        Editor.TextArea.TextView.LineTransformers.Add(new BlockColorizer(() => _map, key => Editor.TryFindResource(key) as Brush));
        _diagnostics = new DiagnosticRenderer(() => _tab?.Diagnostics ?? [], key => Editor.TryFindResource(key) as Brush);
        Editor.TextArea.TextView.BackgroundRenderers.Add(_diagnostics);
        // Paste takes the indent of the target line. Before AvalonEdit's own paste; it keeps the cases this one does not take.
        CommandManager.AddPreviewCanExecuteHandler(Editor.TextArea, OnPastePreviewCanExecute);
        CommandManager.AddPreviewExecutedHandler(Editor.TextArea, OnPastePreviewExecuted);
        Editor.TextArea.PreviewMouseDown += OnPreviewMouseDown;
        Editor.TextArea.PreviewMouseMove += OnPreviewMouseMove;
        Editor.TextArea.PreviewKeyUp += (_, _) => ShowLinkCursor(false);
        Editor.TextArea.TextView.MouseLeave += (_, _) => ShowLinkCursor(false);
        Editor.TextArea.TextView.MouseHover += OnMouseHover;
        Editor.TextArea.TextView.MouseHoverStopped += (_, _) => CancelHover();

        _checkTimer = new DispatcherTimer { Interval = CheckDelay };
        _checkTimer.Tick += (_, _) =>
        {
            _checkTimer.Stop();
            _tab?.Check();
        };

        _caretTimer = new DispatcherTimer { Interval = CaretDelay };
        _caretTimer.Tick += (_, _) =>
        {
            _caretTimer.Stop();
            ReportCaret();
        };
        Editor.TextArea.Caret.PositionChanged += (_, _) =>
        {
            _caretTimer.Stop();
            _caretTimer.Start();
        };

        _foldings = FoldingManager.Install(Editor.TextArea);
        // In front of the folding generator: its element has text, so it ends the line there; the trailing (length 0) must be built first.
        Editor.TextArea.TextView.ElementGenerators.Insert(0, new TrailingGenerator(() => _map, () => _tab, key => Editor.TryFindResource(key) as Brush));
        Editor.TextArea.TextView.VisualLinesChanged += (_, _) => RememberFoldState();

        Editor.TextChanged += OnEditorTextChanged;
        DataContextChanged += OnDataContextChanged;
        WireSuggestions();

        // The tab becomes visible: typing can start at once, and the tools hear where the caret stands.
        Loaded += (_, _) =>
        {
            Editor.Focus();
            JumpToPendingLine();
            ReportCaret();
        };
        Unloaded += (_, _) =>
        {
            _caretTimer.Stop();
            CancelHover();
            CancelSuggest();
        };
    }

    /// <summary>The editor, for tests and for Plan 3b (colorizer, element generator, folding).</summary>
    internal TextEditor Editor => TextBox;

    /// <summary>The clipboard the paste reads; tests set a fake.</summary>
    internal IClipboard Clipboard { get; set; } = new WpfClipboard();

    /// <summary>The foldings of the long sections, for tests.</summary>
    internal FoldingManager Foldings => _foldings;

    /// <summary>The underlines of the diagnostics, for tests.</summary>
    internal DiagnosticRenderer Diagnostics => _diagnostics;

    /// <summary>The tool tip text at a point of the text view (view coordinates), or null.</summary>
    internal string? ToolTipAt(Point viewPoint) =>
        _tab is not null && PositionAt(viewPoint) is { } position
            ? EditorHover.ToolTipAt(_tab, _map, position.Line, position.Column - 1, _tab.Texts)
            : null;

    /// <summary>Test hook: awaited before the assist is asked, so that a test can hold the answer back. Null in the app.</summary>
    internal Func<Task>? BeforeAssist { get; set; }

    /// <summary>The tool tip that opens for a hover, for tests.</summary>
    internal ToolTip HoverToolTip => _hoverToolTip;

    /// <summary>The assist half of the last hover, for tests. Finishes when its answer was shown or dropped.</summary>
    internal Task? PendingHover { get; private set; }

    /// <summary>
    /// The tool tip text at a point of the text view: the lines of <see cref="ToolTipAt"/>, then the lines the assist knows about the field name or
    /// reference value under the point (type, explanation, target row, source), "\n"-joined; null when there are none. The assist reads tables on a
    /// pool thread; a cancellation throws <see cref="OperationCanceledException"/>.
    /// </summary>
    internal Task<string?> ToolTipAtAsync(Point viewPoint, CancellationToken ct = default) => ToolTipWithAsync(viewPoint, AssistOf(_tab), ct);

    // The assist of a tab that is built; null otherwise.
    private static EditorAssist? AssistOf(ObjectTabViewModel? tab) =>
        tab is { State: ObjectTabState.Ready, Result: not null } ? tab.AssistSource?.Invoke() : null;

    private async Task<string?> ToolTipWithAsync(Point viewPoint, EditorAssist? assist, CancellationToken ct)
    {
        var lines = new List<string>();
        if (ToolTipAt(viewPoint) is { } text)
        {
            lines.Add(text);
        }

        if (_tab is { } tab && assist is not null && PositionAt(viewPoint) is { } position)
        {
            lines.AddRange(await AssistLinesAsync(tab, assist, position.Line, position.Column - 1, ct));
        }

        return lines.Count == 0 ? null : string.Join("\n", lines);
    }

    private TextViewPosition? PositionAt(Point viewPoint)
    {
        var textView = Editor.TextArea.TextView;
        return textView.GetPositionFloor(viewPoint + textView.ScrollOffset);
    }

    // The field name or reference value at the position (1-based line, 0-based column), described by the assist. A new row says nothing, except
    // the bare key of a junction row: that is the value of the section's other end.
    private async Task<IReadOnlyList<string>> AssistLinesAsync(ObjectTabViewModel tab, EditorAssist assist, int line, int column, CancellationToken ct)
    {
        if (tab.State != ObjectTabState.Ready || tab.Result is not { } result || line > Editor.Document.LineCount)
        {
            return [];
        }

        // The document and the map are read here, before the first await: after it the user may have typed.
        var graph = assist.Stores.Graph;
        var document = Editor.Document;
        var lineText = document.GetText(document.GetLineByNumber(line));
        var caret = CaretSection.Resolve(document, line, _map, result.View, graph, result.Category);
        var hit = CandidateFill.OutsideRowBlock(CaretFieldResolver.Resolve(lineText, column, caret, result.View, result.Category, graph), lineText, LineAt,
            line, result.Category);
        if (hit is { Kind: CaretFieldKind.NewRow, Length: > 0, Section: { } section } && graph.IsJunction(section.Table))
        {
            hit = hit with { Kind = CaretFieldKind.Value };
        }

        // The position is the floor of the point, so the end of the line means the point stands right of the text (behind the line or on its
        // trailing): that is not the value the line ends with. The end of an empty value still is the field.
        if (hit is not { Kind: not CaretFieldKind.NewRow } field || (field is { Kind: CaretFieldKind.Value, Length: > 0 } && column >= lineText.Length))
        {
            return [];
        }

        var definition = graph.Current(field.Table);
        // Nothing typed yet in a reference field: there is no value to describe, so the field is.
        var isReference = field.Kind == CaretFieldKind.Value && field.Length > 0 && definition?.Fields[field.FieldIndex].Reference is not null;
        var valueIsEmpty = definition is not null && CaretFieldResolver.ValueIsEmpty(lineText, field, definition);
        var withName = EditorHover.LinkAt(_map, line, column) is null;
        var value = isReference ? lineText.Substring(field.Start, field.Length) : string.Empty;
        // A field of a row in a section with prefill also tells how its values spread for the row's candidate (spec Vorbelegen 5.5, 5.7).
        var rule = field.Section is { } rowSection ? ObjectText.RuleFor(result.Category, rowSection.Table, rowSection.FieldName) : null;
        var templateRoot = rule?.Candidates is { Prefill: true } ? field.Section!.FieldName ?? rule.FieldName : null;
        var candidate = templateRoot is not null && definition is not null ? RowCandidate.KeyAt(LineAt, line, definition, rule!) : null;
        if (BeforeAssist is { } hold)
        {
            await hold();
        }

        var lines = new List<string>();
        if (isReference)
        {
            if (await assist.DescribeValueAsync(field.Table, field.FieldIndex, value, result.Order, ct) is { } valueDescription)
            {
                lines.AddRange(AssistText.ValueLines(valueDescription, withName, tab.Texts));
            }
        }
        else if (await assist.DescribeFieldAsync(field.Table, field.FieldIndex, result.Category, result.Order, ct) is { } fieldDescription)
        {
            lines.AddRange(AssistText.FieldLines(fieldDescription, valueIsEmpty, tab.TranslateTitle, tab.Texts));
        }

        if (candidate is not null
            && (await assist.TemplatesAsync(field.Table, rule!.Candidates!.FieldName, templateRoot, result.Order, ct)).GetValueOrDefault(candidate) is { } template
            && template.Stats.TryGetValue(field.FieldName, out var stats))
        {
            lines.Add(AssistText.TemplateLine(stats, tab.Texts));
        }

        return lines;
    }

    /// <summary>
    /// Opens the target of the Link span under the point (view coordinates of the text view) in the tab, or in a new tab; false when the point is not
    /// on a link of an intact line.
    /// </summary>
    internal bool TryOpenLinkAt(Point viewPoint, bool newTab)
    {
        if (LinkAt(viewPoint) is not { Target: { } target })
        {
            return false;
        }

        _tab!.NavigateTo(target, newTab);
        return true;
    }

    private TextSpan? LinkAt(Point viewPoint)
    {
        var textView = Editor.TextArea.TextView;
        return _tab is not null && textView.GetPositionFloor(viewPoint + textView.ScrollOffset) is { } position
            ? EditorHover.LinkAt(_map, position.Line, position.Column - 1)
            : null;
    }

    // Ctrl+click follows a link (Shift: in a new tab), the middle button opens it in a new tab; a click without Ctrl only places the caret.
    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        var point = e.GetPosition(Editor.TextArea.TextView);
        var open = e.ChangedButton switch
        {
            MouseButton.Left when Keyboard.Modifiers.HasFlag(ModifierKeys.Control) => TryOpenLinkAt(point, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)),
            MouseButton.Middle => TryOpenLinkAt(point, true),
            _ => false,
        };
        if (open)
        {
            e.Handled = true;
        }
    }

    private void OnPreviewMouseMove(object sender, MouseEventArgs e) =>
        ShowLinkCursor(Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && LinkAt(e.GetPosition(Editor.TextArea.TextView)) is not null);

    // The cursor of the text view wins over the one the text area sets, so the hand stays while Ctrl is held over a link.
    private void ShowLinkCursor(bool show)
    {
        if (show)
        {
            Editor.TextArea.TextView.Cursor = Cursors.Hand;
        }
        else
        {
            Editor.TextArea.TextView.ClearValue(CursorProperty);
        }
    }

    private void OnMouseHover(object? sender, MouseEventArgs e)
    {
        if (ShowHoverAt(e.GetPosition(Editor.TextArea.TextView)))
        {
            e.Handled = true;
        }
    }

    /// <summary>
    /// Shows the synchronous lines of the tool tip at once and asks the assist for the rest. The answer replaces the tool tip only while the hover
    /// is the current one: a stop, a text change, another tab or the next hover drops it. True when the synchronous part showed something.
    /// </summary>
    internal bool ShowHoverAt(Point viewPoint)
    {
        CancelHover();
        var shown = ToolTipAt(viewPoint);
        if (shown is not null)
        {
            OpenHoverToolTip(shown);
        }

        _hoverCts = new CancellationTokenSource();
        PendingHover = ShowAssistAsync(viewPoint, shown, _hoverNumber, AssistOf(_tab), _hoverCts.Token);
        return shown is not null;
    }

    // Nobody awaits the hover: a fault must not stay in its task. It is logged and drops the hover; only the current one closes the tool tip.
    private async Task ShowAssistAsync(Point viewPoint, string? shown, int number, EditorAssist? assist, CancellationToken ct)
    {
        if (assist is null)
        {
            return;
        }

        try
        {
            var text = await ToolTipWithAsync(viewPoint, assist, ct);
            if (text is not null && text != shown && number == _hoverNumber)
            {
                OpenHoverToolTip(text);
            }
        }
        catch (OperationCanceledException)
        {
            // The hover was dropped; nothing to show.
        }
        catch (Exception ex)
        {
            assist.LogFailure("hover", ex);
            if (number == _hoverNumber)
            {
                CancelHover();
            }
        }
    }

    private void OpenHoverToolTip(string text)
    {
        _hoverToolTip.Content = text;
        _hoverToolTip.PlacementTarget = Editor.TextArea.TextView;
        // At the mouse again after a tool tip at the caret (Ctrl+Space).
        _hoverToolTip.ClearValue(System.Windows.Controls.ToolTip.PlacementProperty);
        _hoverToolTip.ClearValue(System.Windows.Controls.ToolTip.PlacementRectangleProperty);
        _hoverToolTip.IsOpen = true;
    }

    // Closes the tool tip and makes every answer that is still on its way stale.
    private void CancelHover()
    {
        _hoverNumber++;
        _hoverCts?.Cancel();
        _hoverCts?.Dispose();
        _hoverCts = null;
        _hoverToolTip.IsOpen = false;
        _caretToolTipOpen = false;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        _checkTimer.Stop();
        _caretTimer.Stop();
        CancelHover();
        CancelSuggest();
        if (_tab is not null)
        {
            _tab.PropertyChanged -= OnTabPropertyChanged;
            _tab.EditorRequested -= OnEditorRequested;
        }

        _tab = e.NewValue as ObjectTabViewModel;
        if (_tab is not null)
        {
            _tab.PropertyChanged += OnTabPropertyChanged;
            _tab.EditorRequested += OnEditorRequested;
        }

        ShowTabText();
        RebuildMap();
    }

    private void OnTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ObjectTabViewModel.Text))
        {
            ShowTabText();
        }
        else if (e.PropertyName == nameof(ObjectTabViewModel.Block))
        {
            // A new block (an apply, a rebuild): the list belongs to the text before it.
            CancelSuggest();
            RebuildMap();
        }
        else if (e.PropertyName == nameof(ObjectTabViewModel.Diagnostics))
        {
            Editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
        }
        else if (e.PropertyName == nameof(ObjectTabViewModel.HeadLineLength))
        {
            SetReadOnlyHead();
        }
    }

    private void OnEditorTextChanged(object? sender, EventArgs e)
    {
        // A tool tip that is still being made, or shown, belongs to the text as it was.
        CancelHover();
        if (!_settingText && _tab is not null)
        {
            _tab.Text = Editor.Text;
            _checkTimer.Stop();
            _checkTimer.Start();
        }
    }

    private void ShowTabText()
    {
        var text = _tab?.Text ?? string.Empty;
        if (!string.Equals(Editor.Text, text, StringComparison.Ordinal))
        {
            _settingText = true;
            try
            {
                Editor.Text = text;
            }
            finally
            {
                _settingText = false;
            }

            _checkTimer.Stop();
            RebuildMap();
        }

        SetReadOnlyHead();
    }

    // The map belongs to the baseline block. A document with unapplied text (the tab is shown again) is matched to the block line by line;
    // typing keeps the map (anchors follow).
    private void RebuildMap()
    {
        _map?.Dispose();
        _map = _tab?.Block is { } block ? BlockLineMap.Create(Editor.Document, block) : null;
        // A block shown (opened, built, applied, shown again) is checked like typed text: a warning on a row nobody touched (a required field
        // saved empty earlier) is then visible without typing.
        if (_map is not null)
        {
            _checkTimer.Stop();
            _checkTimer.Start();
        }

        UpdateFoldings();
        Editor.TextArea.TextView.Redraw();
        JumpToPendingLine();
        ReportCaret();
    }

    // The row target of an opened tab. The tab raises Block before it sets the text of that block, so the line is taken only when the document
    // shows the block; taken earlier it would be lost on the old (or empty) document.
    private void JumpToPendingLine()
    {
        if (IsLoaded && _tab?.Block is { } block && string.Equals(Editor.Text, block.Text, StringComparison.Ordinal)
            && _tab.TakePendingBlockLine() is { } line)
        {
            JumpToBlockLine(line);
        }
    }

    // Only the view that is shown reports and performs requests: a view that was closed keeps its DataContext (and with it the events).
    private void ReportCaret()
    {
        if (_tab is null || !IsLoaded)
        {
            return;
        }

        var graph = _tab.GraphSource?.Invoke();
        var caret = CaretSection.Resolve(Editor.Document, Editor.TextArea.Caret.Line, _map, _tab.Result?.View, graph, _tab.Result?.Category);
        if (_tab.Result is { } result && graph is not null && ValueAtCaret(caret, result, graph) is { } field)
        {
            caret = caret with { Value = new CaretValueField(field.Table, field.FieldIndex, field.FieldName) };
        }

        _tab.SetCaret(caret);
    }

    // The value field under the caret; <paramref name="caret"/> is the caret line with its section.
    private CaretField? ValueAtCaret(CaretPosition caret, ObjectBuildResult result, ReferenceGraph graph)
    {
        var line = Editor.Document.GetLineByNumber(caret.Line);
        return CaretValue.At(Editor.Document.GetText(line), Editor.TextArea.Caret.Offset - line.Offset, caret, LineAt, result.View, result.Category, graph);
    }

    private void OnEditorRequested(object? sender, EditorRequest request)
    {
        if (!IsLoaded)
        {
            return;
        }

        switch (request)
        {
            case EditorRequest.InsertCandidates insert:
                InsertCandidates(insert.Candidates);
                break;
            case EditorRequest.JumpToBlockLine jump:
                JumpToBlockLine(jump.BlockLineIndex);
                break;
            case EditorRequest.AppendSectionHead append:
                AppendSectionHead(append.Head);
                break;
            case EditorRequest.ReplaceValue replace:
                ReplaceValue(replace.Field, replace.Text);
                break;
        }
    }

    // The candidates at the caret line, read like the typing suggestions read it (CandidateFill), in one change of the text. Without the result
    // or the graph the line cannot be read: every candidate goes below.
    private void InsertCandidates(IReadOnlyList<CandidateInsert> candidates)
    {
        if (candidates.Count == 0)
        {
            return;
        }

        var document = Editor.Document;
        var number = Editor.TextArea.Caret.Line;
        var line = document.GetLineByNumber(number);
        var plan = _tab is { Result: { } result } tab && tab.GraphSource?.Invoke() is { } graph
            ? CandidateFill.Plan(candidates, LineAt, Editor.TextArea.Caret.Offset - line.Offset,
                CaretSection.Resolve(document, number, _map, result.View, graph, result.Category), result.View, result.Category, graph)
            : new CandidateFillPlan(null, candidates);
        int? caret = null;
        using (document.RunUpdate())
        {
            if (plan.Fill is { } fill)
            {
                caret = CandidateFill.Apply(document, line, fill);
            }

            // Below the row block of the filled line, which a whole row has made longer; the caret stays on the filled line.
            if (plan.Below.Count > 0)
            {
                var below = InsertBelow(number, plan.Below);
                caret ??= below;
            }
        }

        if (caret is { } offset)
        {
            MoveCaret(offset);
        }
    }

    // The field is read again at the caret as it stands now: the request was made for the field reported last, and the caret may have moved since.
    private void ReplaceValue(CaretValueField wanted, string text)
    {
        if (_tab is not { Result: { } result } tab || tab.GraphSource?.Invoke() is not { } graph)
        {
            return;
        }

        var document = Editor.Document;
        var caret = CaretSection.Resolve(document, Editor.TextArea.Caret.Line, _map, result.View, graph, result.Category);
        if (ValueAtCaret(caret, result, graph) is not { } field
            || !string.Equals(field.Table, wanted.Table, StringComparison.OrdinalIgnoreCase) || field.FieldIndex != wanted.FieldIndex)
        {
            return;
        }

        // An open suggestion list belongs to the value that goes away.
        CancelSuggest();
        var start = document.GetLineByNumber(caret.Line).Offset + field.Start;
        document.Replace(start, field.Length, text);
        MoveCaret(start + text.Length);
        // The request comes from a tool window: typing goes on here.
        Window.GetWindow(this)?.Activate();
        Editor.TextArea.Focus();
    }

    // Below the row block of the line: the lines that stand deeper than a row line (the field lines of the row, blank lines between them
    // included) stay with their row. On a section head the next line is a row line, so the new rows go directly below the head.
    // Document.Insert ends behind the read-only head. Returns the cursor place of the first new row.
    private int InsertBelow(int lineNumber, IReadOnlyList<CandidateInsert> candidates)
    {
        var document = Editor.Document;
        var last = InsertText.LastLineOfRow(LineAt, lineNumber);
        var end = document.GetLineByNumber(last).EndOffset;
        var first = candidates[0].Lines;
        var lines = new CandidateLines(candidates.SelectMany(candidate => candidate.Lines.Lines).ToList(), first.CursorLine, first.CursorColumn);
        var (text, cursorOffset) = InsertText.Row(lines, ObjectText.RowIndentSpaces);
        document.Insert(end, "\n" + text);
        return end + 1 + cursorOffset;
    }

    // The text of a 1-based document line; null behind the last one.
    private string? LineAt(int number) => number <= Editor.Document.LineCount ? Editor.Document.GetText(Editor.Document.GetLineByNumber(number)) : null;

    // Where a paste lands: the start of the selection (also a backward one), the caret without a selection.
    private int PasteOffset()
    {
        var selection = Editor.TextArea.Selection;
        return selection.IsEmpty ? Editor.TextArea.Caret.Offset : selection.SurroundingSegment.Offset;
    }

    // A paste of text (not a whole line, which the editor places itself) at a place that can be inserted into is ours.
    private bool IsOurPaste() => Clipboard.HasText() && !Clipboard.HasWholeLine() && Editor.TextArea.ReadOnlySectionProvider.CanInsert(PasteOffset());

    // The injected clipboard decides, so that the command is available whenever the paste has its text. Only probes; the text is read on execute.
    private void OnPastePreviewCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        if (e.Command == ApplicationCommands.Paste && IsOurPaste())
        {
            e.CanExecute = true;
            e.Handled = true;
        }
    }

    private void OnPastePreviewExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (e.Command == ApplicationCommands.Paste && TryPaste())
        {
            e.Handled = true;
        }
    }

    /// <summary>
    /// Replaces the selection with the clipboard text moved to the indent of the target line. False, and nothing changed, when the paste is not
    /// ours: a whole line, no or empty text, or a read-only place; the editor's own paste then runs.
    /// </summary>
    internal bool TryPaste()
    {
        if (!IsOurPaste() || Clipboard.GetText() is not { Length: > 0 } text)
        {
            return false;
        }

        var document = Editor.Document;
        var start = PasteOffset();
        var line = document.GetLineByOffset(start);
        var before = document.GetText(line.Offset, start - line.Offset);
        var lineText = document.GetText(line);
        var targetIndent = new string(' ', lineText.Length - lineText.TrimStart(' ').Length);
        var targetIsBlank = string.IsNullOrWhiteSpace(lineText);
        var pasted = InsertText.Reindent(text, targetIndent, string.IsNullOrWhiteSpace(before), targetIsBlank);
        if (targetIsBlank && pasted.Contains('\n', StringComparison.Ordinal))
        {
            // A block replaces the blank line from its start: it carries the indent of its first line itself.
            var selection = Editor.TextArea.Selection;
            var end = Math.Max(line.EndOffset, selection.IsEmpty ? start : selection.SurroundingSegment.EndOffset);
            Editor.TextArea.Selection = Selection.Create(Editor.TextArea, line.Offset, end);
        }

        Editor.TextArea.Selection.ReplaceSelectionWithText(pasted);
        Editor.TextArea.Caret.BringCaretToView();
        return true;
    }

    // The baseline line while it is intact; the caret stands behind its indent.
    private void JumpToBlockLine(int blockLineIndex)
    {
        if (_map?.DocumentLineOf(blockLineIndex) is not { } number)
        {
            return;
        }

        var line = Editor.Document.GetLineByNumber(number);
        MoveCaret(line.Offset + IndentOf(line));
    }

    private void AppendSectionHead(string head)
    {
        var document = Editor.Document;
        document.Insert(document.TextLength, "\n\n" + head + "\n" + new string(' ', ObjectText.RowIndentSpaces));
        MoveCaret(document.TextLength);
    }

    private void MoveCaret(int offset)
    {
        Editor.TextArea.ClearSelection();
        Editor.TextArea.Caret.Offset = offset;
        Editor.ScrollToLine(Editor.TextArea.Caret.Line);
    }

    // Leading spaces of a line that has content; an empty or blank line counts as no indent.
    private int IndentOf(DocumentLine line)
    {
        var text = Editor.Document.GetText(line);
        var indent = text.Length - text.TrimStart(' ').Length;
        return indent == text.Length ? 0 : indent;
    }

    // One folding per long section of the block, folded unless the tab remembers the section as unfolded. They follow the text as segments.
    private void UpdateFoldings()
    {
        var foldings = new List<(SectionFolding Folding, NewFolding New)>();
        if (_map is not null && _tab?.Block is { } block && Editor.Document.TextLength > 0)
        {
            var document = Editor.Document;
            var map = _map;
            foreach (var folding in BlockFolding.Compute(block, line => map.DocumentLineOf(line) is { } number ? document.GetLineByNumber(number).EndOffset : null))
            {
                foldings.Add((folding, new NewFolding(folding.StartOffset, folding.EndOffset) { Name = _tab.Texts.ObjectsMoreRows(folding.HiddenRows) }));
            }
        }

        _updatingFoldings = true;
        try
        {
            _foldings.UpdateFoldings(foldings.Select(f => f.New), -1);
            foreach (var section in _foldings.AllFoldings.ToList())
            {
                var folding = foldings.FirstOrDefault(f => f.Folding.StartOffset == section.StartOffset).Folding;
                section.Tag = folding?.Section;
                section.IsFolded = folding is null || _tab?.IsSectionExpanded(folding.Section) != true;
            }
        }
        finally
        {
            _updatingFoldings = false;
        }
    }

    // The user folded or unfolded a section: the tab remembers it, so that it survives a rebuild after an apply.
    private void RememberFoldState()
    {
        if (_updatingFoldings || _tab is null)
        {
            return;
        }

        foreach (var section in _foldings.AllFoldings)
        {
            if (section.Tag is int index && _tab.IsSectionExpanded(index) == section.IsFolded)
            {
                _tab.SetSectionExpanded(index, !section.IsFolded);
            }
        }
    }

    // The head line [0, HeadLineLength] cannot be edited inside; inserting at its end stays allowed so that the user can begin a new line there.
    private void SetReadOnlyHead()
    {
        _readOnlySegments.Clear();
        var length = Math.Min(_tab?.HeadLineLength ?? 0, Editor.Document.TextLength);
        if (length > 0)
        {
            _readOnlySegments.Add(new TextSegment { StartOffset = 0, Length = length });
        }
    }
}
