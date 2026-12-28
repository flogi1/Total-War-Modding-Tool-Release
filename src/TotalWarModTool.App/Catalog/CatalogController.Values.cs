using System.Diagnostics;
using TotalWarModTool.Catalog;
using TotalWarModTool.Objects;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App;

// The value list (spec 5.9): with the setting "Catalog" or "Both" the catalog shows the suggestions of the field whose value stands at the caret,
// from the same source as the suggestion popup, and sets the chosen one through the editor of the tab.
public sealed partial class CatalogController
{
    private CancellationTokenSource? _valuesCts;
    private Task _pendingValues = Task.CompletedTask;

    // The field at the caret: its suggestions are being read, are shown, or there are none. Null when the caret stands in no value to follow.
    private ValueRequest? _values;

    // The field whose values the catalog shows; null when it shows anything else. Not _values while the answer for the next field is on its way.
    private ValueRequest? _shownValues;

    // The section table of the last own insert, while the caret stands where that insert left it. The editor leaves it in a value of the row it
    // wrote: a value list there would make the next double click overwrite that row, so no values are wanted. Reported is false until the followed
    // tab reports its caret, which it does with a delay; the caret known before that is still the old one. Null without a hold.
    private (string Table, bool Reported)? _insertHold;

    /// <summary>The last query for the values of a field (completed when none ran); it never throws. For tests.</summary>
    internal Task PendingValues => _pendingValues;

    /// <summary>Awaited before each query for the values of a field; lets a test hold a query. Null in the app.</summary>
    internal Func<Task>? BeforeValues { get; set; }

    /// <summary>
    /// Follows the field at the caret: starts the query for a new one, cancels the query for one the caret left. False when there is no field
    /// whose values are wanted.
    /// </summary>
    private bool FollowValueField(ObjectTabViewModel? tab)
    {
        if (WantedValues(tab) is not { } wanted)
        {
            StopValues();
            return false;
        }

        if (_values is { } current && current.IsSame(wanted))
        {
            return true;
        }

        StopValues();
        _values = wanted;
        var cts = new CancellationTokenSource();
        _valuesCts = cts;
        _pendingValues = AskValuesAsync(wanted, cts);
        return true;
    }

    private ValueRequest? WantedValues(ObjectTabViewModel? tab) =>
        _insertHold is null
        && _objects.SuggestionDisplay is SuggestionDisplay.Catalog or SuggestionDisplay.Both
        && tab is { State: ObjectTabState.Ready or ObjectTabState.Building, Result: { } result, Caret: { Value: { } field } caret }
        && _objects.Assist() is { } assist
            ? new ValueRequest(tab, result, assist, field, EditorAssist.NamesFor(result.Category, caret.Section, field.FieldName))
            : null;

    private async Task AskValuesAsync(ValueRequest request, CancellationTokenSource cts)
    {
        var field = request.Field;
        var watch = Stopwatch.StartNew();
        try
        {
            // The levels of a passed-through section come from the text (spec 5.6), read here for the caret that asked, before any wait.
            var parents = ThroughSuggestions.ForParentField(request.Result.Category, request.Assist.Stores.Graph, request.Tab.Caret?.Section,
                field.FieldName, request.Tab.Text, request.Result.View);
            if (BeforeValues is { } before)
            {
                await before();
            }

            var suggestions = parents
                ?? await request.Assist.SuggestionsAsync(field.Table, field.FieldIndex, request.Result.Order, cts.Token, request.Names);

            // Back on the UI thread. A newer move asked for another field or for none: this answer belongs to nothing shown.
            if (!ReferenceEquals(_values, request))
            {
                return;
            }

            // A reference to a table without rows comes as a reference with an empty list: nothing to choose either.
            if (suggestions.Items.Count > 0)
            {
                Stop();
                _shownValues = request;
                _log.Info($"Catalog: values of {field.Table}.{field.FieldName}: {suggestions.Items.Count} in {watch.ElapsedMilliseconds} ms");
                _vm.ShowValues(field.Table + "." + field.FieldName, field.FieldName, suggestions);
            }
            else if (_shownValues is not null)
            {
                LeaveValues(request.Tab);
            }
            else
            {
                return;
            }

            ShowInsertHints(request.Tab);
        }
        catch (OperationCanceledException)
        {
            // Cancelled by the next move; nothing to show.
        }
        catch (Exception ex)
        {
            // A failure of the query itself is logged by the assist and comes as no suggestions.
            _log.Error($"Catalog: the values of {field.Table}.{field.FieldName} could not be shown.", ex);
        }
        finally
        {
            if (ReferenceEquals(_valuesCts, cts))
            {
                _valuesCts = null;
            }

            cts.Dispose();
        }
    }

    // Called before the request: a query still running for the old caret must not answer into the candidates.
    private void HoldAfterInsert(SectionKey section)
    {
        StopValues();
        _insertHold = (section.Table, false);
    }

    // The tab reported another caret. The first one after an insert is where the insert left it, unless it stands in another section (the new row
    // never does); every later one ends the hold. An insert that did not move the caret reports none: one move in its section is then held back.
    private void OnCaretReported(ObjectTabViewModel tab)
    {
        if (_insertHold is { } hold)
        {
            _insertHold = !hold.Reported && tab.Caret?.Section is { } section
                && string.Equals(ObjectText.ShortTableName(section.Table), ObjectText.ShortTableName(hold.Table), StringComparison.OrdinalIgnoreCase)
                    ? hold with { Reported = true }
                    : null;
        }
    }

    // Cancels a running query and forgets the field at the caret. The list shown stays until something else is shown.
    private void StopValues()
    {
        _values = null;
        var cts = _valuesCts;
        _valuesCts = null;
        cts?.Cancel();
    }

    // From the value list (or from anything else) to what the catalog shows without one.
    private void LeaveValues(ObjectTabViewModel? tab)
    {
        _shownValues = null;
        ShowNormal(tab);
    }

    // The editor checks the field at the caret once more; here the list has to belong to the tab and its result.
    private void InsertValue(ValueRow row)
    {
        if (SelectedTab() is { } tab && _shownValues is { } shown && ReferenceEquals(shown.Tab, tab) && ReferenceEquals(shown.Result, tab.Result)
            && InsertReason(tab) is null)
        {
            tab.RequestReplaceValue(shown.Field, row.Text);
        }
    }

    /// <summary>One query for values: the tab and its result, the assist (one per instance of the stores), the field and the rule that names its rows.</summary>
    private sealed record ValueRequest(ObjectTabViewModel Tab, ObjectBuildResult Result, EditorAssist Assist, CaretValueField Field, CandidateRule? Names)
    {
        public bool IsSame(ValueRequest other) =>
            ReferenceEquals(Tab, other.Tab) && ReferenceEquals(Result, other.Result) && ReferenceEquals(Assist, other.Assist)
            && Field == other.Field && ReferenceEquals(Names, other.Names);
    }
}
