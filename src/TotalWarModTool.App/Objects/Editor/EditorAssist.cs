using TotalWarModTool.Catalog;
using TotalWarModTool.Logging;
using TotalWarModTool.Objects;

namespace TotalWarModTool.App;

/// <summary>
/// The suggestions and descriptions of the block editor (spec 5.5, 5.6) over the stores of the object view. Every call reads tables, so it runs
/// on a pool thread; the UI thread never loads a table. One per <see cref="ObjectStores"/>. A failure other than a cancellation is logged
/// (never the value or the typed text) and answered with no suggestions or no description.
/// </summary>
internal sealed class EditorAssist
{
    private readonly SuggestionSource _suggestions;
    private readonly FieldInfo _fields;
    private readonly RowTemplateSource _templates;
    private readonly IAppLog _log;

    public EditorAssist(ObjectStores stores, IAppLog log)
    {
        ArgumentNullException.ThrowIfNull(stores);
        ArgumentNullException.ThrowIfNull(log);
        Stores = stores;
        _log = log;
        _suggestions = new SuggestionSource(stores.Schema.Schema!, stores.Graph, stores.Tables, stores.Loc);
        _fields = new FieldInfo(stores.Graph, stores.Tables, stores.Loc, _suggestions);
        _templates = new RowTemplateSource(stores.Graph, stores.Tables);
    }

    /// <summary>
    /// The candidate rule of the section when <paramref name="fieldName"/> is its candidate field: the rows of that field are then named as the
    /// catalog names them. Null otherwise, also outside a section.
    /// </summary>
    public static CandidateRule? NamesFor(CategoryDefinition? category, SectionKey? section, string fieldName)
    {
        ArgumentNullException.ThrowIfNull(fieldName);
        return section is { } key && ObjectText.RuleFor(category, key.Table, key.FieldName)?.Candidates is { } candidates
            && string.Equals(fieldName, candidates.FieldName, StringComparison.OrdinalIgnoreCase)
            ? candidates
            : null;
    }

    /// <summary>The stores the assist reads; another instance of the stores needs another assist.</summary>
    public ObjectStores Stores { get; }

    /// <summary>
    /// What can be typed into the field; <see cref="Suggestions.None"/> after a failure. <paramref name="names"/>: the candidate rule of the
    /// section, so that the candidate field names its rows as the catalog does (<see cref="SuggestionSource.For"/>).
    /// </summary>
    public Task<Suggestions> SuggestionsAsync(string table, int fieldIndex, LoadOrder order, CancellationToken ct, CandidateRule? names = null) =>
        RunAsync("suggestions", table, Suggestions.None, () => _suggestions.For(table, fieldIndex, order, ct, names), ct);

    /// <summary>
    /// The templates for new rows of the section table by candidate key (spec Vorbelegen 5.2); empty after a failure. The catalog, the typed
    /// suggestions and the tool tip all ask here, so they share one cache.
    /// </summary>
    public Task<IReadOnlyDictionary<string, RowTemplate>> TemplatesAsync(string table, string candidateField, string? rootField, LoadOrder order,
        CancellationToken ct) =>
        RunAsync("templates", table, NoTemplates, () => _templates.For(table, candidateField, rootField, order, ct), ct);

    private static readonly IReadOnlyDictionary<string, RowTemplate> NoTemplates = new Dictionary<string, RowTemplate>();

    /// <summary>The description for the tool tip over a field name; null for an unknown field and after a failure.</summary>
    public Task<FieldDescription?> DescribeFieldAsync(string table, int fieldIndex, CategoryDefinition? category, LoadOrder order, CancellationToken ct) =>
        RunAsync("field description", table, null, () => _fields.For(table, fieldIndex, category, order, ct), ct);

    /// <summary>The description for the tool tip over a reference value; null for a field without reference and after a failure.</summary>
    public Task<ValueDescription?> DescribeValueAsync(string table, int fieldIndex, string value, LoadOrder order, CancellationToken ct) =>
        RunAsync("value description", table, null, () => _fields.ForValue(table, fieldIndex, value, order, ct), ct);

    /// <summary>
    /// Logs a failure of the editor around the assist (<paramref name="what"/>: what the editor was doing) in the form of the assist's own
    /// failures: the exception type only, never its text, which may hold the value or the text the user typed.
    /// </summary>
    public void LogFailure(string what, Exception ex)
    {
        ArgumentNullException.ThrowIfNull(what);
        ArgumentNullException.ThrowIfNull(ex);
        _log.Error($"Editor assist: {what} failed: {ex.GetType().Name}");
    }

    private async Task<T> RunAsync<T>(string what, string table, T onFailure, Func<T> read, CancellationToken ct)
    {
        try
        {
            return await Task.Run(read, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // The message carries the exception type only: its text may hold the value or the text the user typed.
            _log.Error($"Editor assist: {what} failed for {table}: {ex.GetType().Name}");
            return onFailure;
        }
    }
}
