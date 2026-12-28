using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using TotalWarModTool.Catalog;
using TotalWarModTool.Objects;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App;

// The suggestions while typing (spec 5.5): a reference, a field with few values or a bool offers its values in AvalonEdit's completion window;
// an empty line, or a row line that fits nothing, offers the candidates of its section and takes the whole row, as does the value of the
// candidate field on a row head without field lines below it. The assist reads on a pool
// thread; an answer that comes after the text, the caret or the tab changed is dropped.
public sealed partial class ObjectEditorView
{
    /// <summary>How long typing must rest before the suggestions are asked for.</summary>
    internal static readonly TimeSpan SuggestDelay = TimeSpan.FromMilliseconds(150);

    private readonly DispatcherTimer _suggestTimer = new() { Interval = SuggestDelay };
    private int _suggestCaret;
    private CancellationTokenSource? _suggestCts;
    private int _changeStamp;
    // Counts the requests; a failing request closes the list only while it is the last one.
    private int _suggestNumber;
    // The hover tool tip shows the field at the caret (Ctrl+Space), not a hover.
    private bool _caretToolTipOpen;
    private CompletionWindow? _completion;
    // The items of the open window for the part typed since its start.
    private Func<string, IReadOnlyList<ICompletionData>>? _completionItems;

    /// <summary>The open suggestion list, for tests; null while none is open.</summary>
    internal CompletionWindow? SuggestWindow => _completion;

    /// <summary>The last request started by typing or by Ctrl+Space, for tests. Finishes when its answer was shown or dropped.</summary>
    internal Task? PendingSuggest { get; private set; }

    private void WireSuggestions()
    {
        _suggestTimer.Tick += (_, _) =>
        {
            _suggestTimer.Stop();
            // The caret went elsewhere (a click, an arrow key) since the last character: that place was not typed at.
            if (Editor.TextArea.Caret.Offset == _suggestCaret)
            {
                PendingSuggest = SuggestAsync(explicitRequest: false);
            }
        };
        Editor.TextArea.TextEntered += OnTextEnteredForSuggest;
        // The field tool tip of Ctrl+Space belongs to the caret place; a mouse hover is left alone.
        Editor.TextArea.Caret.PositionChanged += (_, _) =>
        {
            if (_caretToolTipOpen)
            {
                CancelHover();
            }
        };
        Editor.Document.Changed += OnDocumentChangedForSuggest;
        // On the editor like Ctrl+Enter: the bindings of the text area belong to AvalonEdit.
        Editor.InputBindings.Add(new KeyBinding(new RelayCommand(() => PendingSuggest = SuggestAsync(explicitRequest: true)), Key.Space, ModifierKeys.Control));
    }

    // A character restarts the delay; a line break or a blank is no typing at a value. An open list filters itself. With the catalog as
    // the place of the suggestions, typing asks for none (Ctrl+Space still does).
    private void OnTextEnteredForSuggest(object? sender, TextCompositionEventArgs e)
    {
        if (_completion is not null || string.IsNullOrWhiteSpace(e.Text)
            || _tab?.SuggestionDisplaySource?.Invoke() == SuggestionDisplay.Catalog)
        {
            return;
        }

        _suggestCaret = Editor.TextArea.Caret.Offset;
        _suggestTimer.Stop();
        _suggestTimer.Start();
    }

    /// <summary>
    /// Asks the assist what can be typed at the caret and opens the list. <paramref name="explicitRequest"/> (Ctrl+Space): unfiltered, and a field
    /// without suggestions shows its tool tip at the caret. Otherwise filtered by the part typed from the start of the value (or of the new row) up to
    /// the caret, and nothing opens when nothing matches. Never on the head line, a field name or the fixed text of a sentence.
    /// </summary>
    internal async Task SuggestAsync(bool explicitRequest)
    {
        _suggestTimer.Stop();
        // A newer request always drops the one before it, also when it ends early itself.
        _suggestCts?.Cancel();
        _suggestCts?.Dispose();
        _suggestCts = null;
        var number = ++_suggestNumber;
        if (_tab is not { State: ObjectTabState.Ready, Result: { } result } tab || tab.AssistSource?.Invoke() is not { } assist)
        {
            return;
        }

        // Nobody awaits the request: a fault must not stay in its task. It is logged and drops the request; only the current one closes the list.
        try
        {
            await SuggestWithAsync(tab, result, assist, explicitRequest);
        }
        catch (OperationCanceledException)
        {
            // A newer request, another tab or the view going away dropped this one.
        }
        catch (Exception ex)
        {
            assist.LogFailure("suggestions", ex);
            // Only the list: a delay that runs belongs to typing after this request.
            if (number == _suggestNumber)
            {
                _completion?.Close();
            }
        }
    }

    private async Task SuggestWithAsync(ObjectTabViewModel tab, ObjectBuildResult result, EditorAssist assist, bool explicitRequest)
    {
        // Everything the answer is shown with is read here, before the first await: after it the user may have typed.
        var textArea = Editor.TextArea;
        var document = Editor.Document;
        var caretOffset = textArea.Caret.Offset;
        var line = document.GetLineByOffset(caretOffset);
        if (line.LineNumber <= 1)
        {
            return;
        }

        var graph = assist.Stores.Graph;
        var lineText = document.GetText(line);
        var column = caretOffset - line.Offset;
        var caret = CaretSection.Resolve(document, line.LineNumber, _map, result.View, graph, result.Category);
        if (CaretValue.TypedAt(lineText, column, caret, LineAt, result.View, result.Category, graph) is not { } field)
        {
            return;
        }

        var section = field.Section;
        var wholeRow = field.Kind == CaretFieldKind.NewRow
            || (section is not null
                && CandidateFill.IsRowHeadWithoutFieldLines(lineText, LineAt, line.LineNumber, field, ObjectText.RuleFor(result.Category, section.Table, section.FieldName)));
        // A whole row of a passed-through section names its parent row (spec 5.5); without one in the text none is offered.
        var text = document.Text;
        var through = wholeRow && section is not null
            ? CatalogThrough.At(text, result.View, result.Category, graph, section, field.FieldName, line.LineNumber)
            : null;
        if (through is { Parent: null })
        {
            return;
        }

        // The parent field offers the parent rows of this text, not every row of the parent table (spec 5.6).
        var parents = ThroughSuggestions.ForParentField(result.Category, graph, section, field.FieldName, text, result.View);
        _suggestCts = new CancellationTokenSource();
        var ct = _suggestCts.Token;
        var stamp = _changeStamp;
        bool Stale() => ct.IsCancellationRequested || stamp != _changeStamp || caretOffset != textArea.Caret.Offset || !ReferenceEquals(tab, _tab);

        var typed = explicitRequest ? string.Empty : lineText[field.Start..column];
        var start = line.Offset + field.Start;
        var end = field.Kind == CaretFieldKind.NewRow ? line.EndOffset : start + field.Length;
        var definition = graph.Current(field.Table);
        var valueIsEmpty = definition is not null && CaretFieldResolver.ValueIsEmpty(lineText, field, definition);
        var names = CandidateNamesOf(result.Category, field);
        if (BeforeAssist is { } hold)
        {
            await hold();
        }

        // A new row of a section with prefill takes the template of its candidate (spec Vorbelegen 5.4); read beside the suggestions.
        var templatesTask = field.Section is { FieldName: { } rootField } prefillSection && wholeRow
            && ObjectText.RuleFor(result.Category, prefillSection.Table, prefillSection.FieldName)?.Candidates is { Prefill: true } prefillRule
            ? assist.TemplatesAsync(prefillSection.Table, prefillRule.FieldName, rootField, result.Order, ct)
            : null;
        var suggestions = parents ?? await assist.SuggestionsAsync(field.Table, field.FieldIndex, result.Order, ct, names);
        var templates = templatesTask is null ? null : await templatesTask;
        if (Stale())
        {
            return;
        }

        if (suggestions.Kind == SuggestionKind.None)
        {
            if (explicitRequest
                && await assist.DescribeFieldAsync(field.Table, field.FieldIndex, result.Category, result.Order, ct) is { } description && !Stale())
            {
                OpenCaretToolTip(string.Join("\n", AssistText.FieldLines(description, valueIsEmpty, tab.TranslateTitle, tab.Texts)));
            }

            return;
        }

        var make = ItemFactory(tab, result, graph, field, wholeRow, through?.Parent, templates,
            CatalogThrough.UnknownParentNotice(through, result.Category, tab.TranslateTitle, tab.Texts));
        IReadOnlyList<ICompletionData> ItemsFor(string part) => SuggestionSource.Filter(suggestions, part).Select(make).ToList();
        var items = ItemsFor(typed);
        if (items.Count > 0)
        {
            OpenCompletion(start, end, items, ItemsFor);
        }
    }

    // The candidate rule of the section when the caret field is its candidate field (a new row, or the value of that field): its rows are then
    // named as the catalog names them. Null otherwise.
    private static CandidateRule? CandidateNamesOf(CategoryDefinition? category, CaretField field) =>
        field is { Kind: CaretFieldKind.NewRow, Section: { } section }
            ? ObjectText.RuleFor(category, section.Table, section.FieldName)?.Candidates
            : EditorAssist.NamesFor(category, field.Section, field.FieldName);

    // A value takes the text of the suggestion; a new row, and a row head without field lines (CandidateFill.IsRowHeadWithoutFieldLines), write the
    // whole row (<paramref name="wholeRow"/>) with the suggestion in the candidate field of its section and, in a passed-through section, the
    // parent row it belongs to (<paramref name="parent"/>).
    // A template of the candidate (<paramref name="templates"/>, by key) fills the other fields of the new row.
    // <paramref name="notice"/>: what every whole row says in its description (a parent the text does not have); null for nothing.
    private Func<Suggestion, ICompletionData> ItemFactory(ObjectTabViewModel tab, ObjectBuildResult result, ReferenceGraph graph, CaretField field, bool wholeRow,
        string? parent, IReadOnlyDictionary<string, RowTemplate>? templates, string? notice)
    {
        Brush? BrushOf(string key) => Editor.TryFindResource(key) as Brush;
        string? SourceOf(Suggestion suggestion) => AssistText.SuggestionSourceText(suggestion, tab.Texts);
        if (field is not { Section: { FieldName: { } rootField } section } || !wholeRow)
        {
            return suggestion => new SuggestionCompletionData(suggestion, SourceOf(suggestion), BrushOf);
        }

        CandidateLines Render(string key) => ObjectText.RenderCandidateLine(graph, result.Category, section.Table, rootField, field.FieldName, key,
            templates?.GetValueOrDefault(key)?.Values, parent);
        return suggestion => new NewRowCompletionData(suggestion, SourceOf(suggestion), BrushOf, Render, notice);
    }

    private void OpenCompletion(int start, int end, IReadOnlyList<ICompletionData> items, Func<string, IReadOnlyList<ICompletionData>> itemsFor)
    {
        _completion?.Close();
        var window = EditorCompletion.Open(Editor.TextArea, start, end, items);
        _completion = window;
        _completionItems = itemsFor;
        // After the window's own handler: it selects by the start of the text, which finds nothing when the typed part matched a detail.
        void KeepSelection(object? sender, EventArgs e)
        {
            var list = window.CompletionList;
            if (list.SelectedItem is null && list.CompletionData.Count > 0)
            {
                list.SelectedItem = list.CompletionData[0];
            }
        }

        Editor.TextArea.Caret.PositionChanged += KeepSelection;
        window.Closed += (_, _) =>
        {
            Editor.TextArea.Caret.PositionChanged -= KeepSelection;
            if (ReferenceEquals(_completion, window))
            {
                _completion = null;
                _completionItems = null;
            }
        };
    }

    // Every change makes the answers on their way stale; an open list filters again by the part from its start to the caret.
    private void OnDocumentChangedForSuggest(object? sender, DocumentChangeEventArgs e)
    {
        _changeStamp++;
        if (_completion is not { } window || _completionItems is not { } itemsFor)
        {
            return;
        }

        var caret = Editor.TextArea.Caret.Offset;
        var typed = caret > window.StartOffset ? Editor.Document.GetText(window.StartOffset, caret - window.StartOffset) : string.Empty;
        var items = itemsFor(typed);
        if (items.Count == 0)
        {
            window.Close();
        }
        else
        {
            EditorCompletion.Refill(window, items);
        }
    }

    // The tool tip of a field, below the caret. A hover that is still on its way must not replace it.
    private void OpenCaretToolTip(string text)
    {
        CancelHover();
        var textView = Editor.TextArea.TextView;
        var caret = Editor.TextArea.Caret.CalculateCaretRectangle();
        caret.Offset(-textView.ScrollOffset.X, -textView.ScrollOffset.Y);
        _hoverToolTip.Content = text;
        _hoverToolTip.PlacementTarget = textView;
        _hoverToolTip.Placement = PlacementMode.Bottom;
        _hoverToolTip.PlacementRectangle = caret;
        _hoverToolTip.IsOpen = true;
        _caretToolTipOpen = true;
    }

    // Stops the delay, drops the request on its way and closes the list.
    private void CancelSuggest()
    {
        _suggestTimer.Stop();
        _suggestCts?.Cancel();
        _suggestCts?.Dispose();
        _suggestCts = null;
        _completion?.Close();
    }
}
