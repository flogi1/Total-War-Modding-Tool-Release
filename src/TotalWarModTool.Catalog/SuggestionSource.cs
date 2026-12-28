using System.Globalization;
using TotalWarModTool.Objects;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;

namespace TotalWarModTool.Catalog;

/// <summary>
/// What can be typed into a field of a table (spec 5.5): the keys of the referenced table, the few values a text column holds over the load
/// order, or true and false. Reads only; the table and loc stores do the caching.
/// </summary>
public sealed class SuggestionSource
{
    /// <summary>A text column without reference with at most this many distinct non-empty values offers them (assumption 4).</summary>
    public const int MaxDistinctValues = 50;

    /// <summary>The most suggestions <see cref="Filter"/> returns.</summary>
    public const int MaxShown = 200;

    private static readonly Suggestions BoolSuggestions = new(SuggestionKind.Bool, [new("true", null, null), new("false", null, null)]);

    private readonly GameSchema _schema;
    private readonly ReferenceGraph _graph;
    private readonly TableStore _tables;
    private readonly LocStore _loc;

    public SuggestionSource(GameSchema schema, ReferenceGraph graph, TableStore tables, LocStore loc)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentNullException.ThrowIfNull(loc);
        _schema = schema;
        _graph = graph;
        _tables = tables;
        _loc = loc;
    }

    /// <summary>
    /// The suggestions for field <paramref name="fieldIndex"/> of the current definition of the table (spelled with or without "_tables").
    /// None for an unknown table or field, a key field without reference (a new value), a reference to a table the schema lacks, numbers and colours,
    /// and text columns with no or more than <see cref="MaxDistinctValues"/> distinct non-empty values. A reference lists every row of the target
    /// table in table order (empty when it has none) with the cell of the referenced column (the first key field when the target lacks it), its
    /// loc name and its source; empty cells are left out. Values are sorted by the number of rows descending, then ordinal. Throws only
    /// <see cref="OperationCanceledException"/>.
    /// </summary>
    /// <param name="names">
    /// The candidate rule of the section the field belongs to, or null. When it names this field (its FieldName) and has a NameText, the loc name
    /// of a reference suggestion is the candidate's name in the catalog (NameText, through NameVia); otherwise it is <see cref="ObjectBuilder.DisplayName"/>.
    /// </param>
    public Suggestions For(string table, int fieldIndex, LoadOrder order, CancellationToken ct, CandidateRule? names = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(order);
        ct.ThrowIfCancellationRequested();

        var canonical = _graph.ResolveTableName(ObjectText.ShortTableName(table));
        if (_graph.Current(canonical) is not { } definition || fieldIndex < 0 || fieldIndex >= definition.Fields.Count)
        {
            return Suggestions.None;
        }

        var field = definition.Fields[fieldIndex];
        // A reference is served whether or not it is a key (ruling R8: junction keys pick a row of the target table).
        if (field.Reference is { } reference)
        {
            // The rule names the rows of its candidate field's target, so it only applies to that field; a rule without NameText names nothing.
            var rule = names is { NameText: not null } && string.Equals(names.FieldName, field.Name, StringComparison.OrdinalIgnoreCase) ? names : null;
            return ReferenceSuggestions(reference, rule, order, ct);
        }

        if (field.IsKey)
        {
            return Suggestions.None;
        }

        return field.Type switch
        {
            FieldType.Boolean => BoolSuggestions,
            FieldType.StringU8 or FieldType.StringU16 or FieldType.OptionalStringU8 => ValueSuggestions(canonical, fieldIndex, order, ct),
            _ => Suggestions.None,
        };
    }

    /// <summary>
    /// The suggestions whose text or detail contains <paramref name="typed"/> (trimmed, ignoring case), in their order, at most
    /// <paramref name="max"/>; all of them (up to max) when nothing is typed.
    /// </summary>
    public static IReadOnlyList<Suggestion> Filter(Suggestions suggestions, string typed, int max = MaxShown)
    {
        ArgumentNullException.ThrowIfNull(suggestions);
        ArgumentNullException.ThrowIfNull(typed);
        var part = typed.Trim();
        IEnumerable<Suggestion> matches = part.Length == 0
            ? suggestions.Items
            : suggestions.Items.Where(s => s.Text.Contains(part, StringComparison.OrdinalIgnoreCase)
                || (s.Detail?.Contains(part, StringComparison.OrdinalIgnoreCase) ?? false));
        return matches.Take(Math.Max(max, 0)).ToList();
    }

    private Suggestions ReferenceSuggestions(TableReference reference, CandidateRule? names, LoadOrder order, CancellationToken ct)
    {
        var target = _graph.ResolveTableName(reference.Table);
        if (!_schema.Tables.ContainsKey(target))
        {
            return Suggestions.None;
        }

        var table = _tables.Get(target, order, ct);
        if (table.Definition is not { } definition)
        {
            return Suggestions.None;
        }

        var keyIndex = table.FieldIndex(reference.Column);
        if (keyIndex < 0)
        {
            if (table.KeyFields.Count == 0)
            {
                return Suggestions.None;
            }

            keyIndex = table.KeyFields[0];
        }

        var loc = _loc.Get(order, ct);
        // Named as the catalog names the candidates; a broken NameVia names nothing there either (the catalog reports it).
        var candidateNames = names is null ? null : CandidateNames.For(names, table, definition, loc, out _);
        var type = definition.Fields[keyIndex].Type;
        var items = new List<Suggestion>(table.Rows.Count);
        foreach (var row in table.Rows)
        {
            var text = CellText.Format(type, row.Cells[keyIndex]);
            if (text.Length > 0)
            {
                var detail = candidateNames is not null ? candidateNames.Of(row, text) : ObjectBuilder.DisplayName(loc, new ObjectId(target, [text]));
                items.Add(new Suggestion(text, detail, row.Provenance.Source.Kind, row.Provenance.Source.Name));
            }
        }

        return new Suggestions(SuggestionKind.Reference, items);
    }

    private Suggestions ValueSuggestions(string tableName, int fieldIndex, LoadOrder order, CancellationToken ct)
    {
        var table = _tables.Get(tableName, order, ct);
        if (table.Definition is not { } definition || fieldIndex >= definition.Fields.Count)
        {
            return Suggestions.None;
        }

        var type = definition.Fields[fieldIndex].Type;
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in table.Rows)
        {
            var text = CellText.Format(type, row.Cells[fieldIndex]);
            if (text.Length == 0)
            {
                continue;
            }

            counts[text] = counts.GetValueOrDefault(text) + 1;
            if (counts.Count > MaxDistinctValues)
            {
                return Suggestions.None;
            }
        }

        if (counts.Count == 0)
        {
            return Suggestions.None;
        }

        var items = counts
            .OrderByDescending(static c => c.Value)
            .ThenBy(static c => c.Key, StringComparer.Ordinal)
            .Select(static c => new Suggestion(c.Key, c.Value.ToString(CultureInfo.InvariantCulture), null))
            .ToList();
        return new Suggestions(SuggestionKind.Values, items);
    }
}
