using TotalWarModTool.Objects;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;

namespace TotalWarModTool.Catalog;

/// <summary>
/// What a tooltip over a field name shows (spec 5.6). Table and ReferenceTable are canonical names; ReferenceColumn is spelled as the schema
/// declares it. SampleValues are the first few values of a text column; empty for references, keys, numbers and bools. Explanation is the
/// hand-written entry of the category file, null when it has none.
/// </summary>
public sealed record FieldDescription(
    string Table,
    string Name,
    FieldType Type,
    bool IsKey,
    string? ReferenceTable,
    string? ReferenceColumn,
    IReadOnlyList<string> SampleValues,
    Explanation? Explanation);

/// <summary>
/// What a tooltip over a reference value shows: the canonical target table, the value, its loc name and the pack its row comes from. Source and
/// PackName are null when no row has the value.
/// </summary>
public sealed record ValueDescription(string Table, string Key, string? Name, SourceKind? Source, string? PackName);

/// <summary>The data for the tooltips of the block editor (spec 5.6). Reads only; the table and loc stores do the caching.</summary>
public sealed class FieldInfo
{
    /// <summary>The most sample values a <see cref="FieldDescription"/> carries.</summary>
    public const int MaxSampleValues = 10;

    private readonly ReferenceGraph _graph;
    private readonly TableStore _tables;
    private readonly LocStore _loc;
    private readonly SuggestionSource _suggestions;

    public FieldInfo(ReferenceGraph graph, TableStore tables, LocStore loc, SuggestionSource suggestions)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentNullException.ThrowIfNull(loc);
        ArgumentNullException.ThrowIfNull(suggestions);
        _graph = graph;
        _tables = tables;
        _loc = loc;
        _suggestions = suggestions;
    }

    /// <summary>
    /// The description of field <paramref name="fieldIndex"/> of the current definition of the table (spelled with or without "_tables"); null for
    /// an unknown table or a field outside the definition. The explanation is the first entry of the category for the same table (with or without
    /// "_tables") and field (ignoring case), null without category. Throws only <see cref="OperationCanceledException"/>.
    /// </summary>
    public FieldDescription? For(string table, int fieldIndex, CategoryDefinition? category, LoadOrder order, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(order);
        ct.ThrowIfCancellationRequested();

        var canonical = _graph.ResolveTableName(ObjectText.ShortTableName(table));
        if (_graph.Current(canonical) is not { } definition || fieldIndex < 0 || fieldIndex >= definition.Fields.Count)
        {
            return null;
        }

        var field = definition.Fields[fieldIndex];
        var reference = field.Reference;
        // Samples come only from Values; asking for a reference or a key would load the target table for nothing.
        var isPlainText = field.Type is FieldType.StringU8 or FieldType.StringU16 or FieldType.OptionalStringU8 && reference is null && !field.IsKey;
        var suggestions = isPlainText ? _suggestions.For(canonical, fieldIndex, order, ct) : Suggestions.None;
        IReadOnlyList<string> samples = suggestions.Kind == SuggestionKind.Values
            ? suggestions.Items.Take(MaxSampleValues).Select(static s => s.Text).ToList()
            : [];
        return new FieldDescription(
            canonical,
            field.Name,
            field.Type,
            field.IsKey,
            reference is null ? null : _graph.ResolveTableName(reference.Table),
            reference?.Column,
            samples,
            FindExplanation(category, canonical, field.Name));
    }

    /// <summary>
    /// The description of <paramref name="value"/> typed into a reference field: the canonical target table, the loc name of the value and the
    /// source of the first row of the target table that holds it in the referenced column (the first key field when the target lacks the column).
    /// Null for a field without reference, an unknown table or a field outside the definition. Throws only <see cref="OperationCanceledException"/>.
    /// </summary>
    public ValueDescription? ForValue(string table, int fieldIndex, string value, LoadOrder order, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(order);
        ct.ThrowIfCancellationRequested();

        var canonical = _graph.ResolveTableName(ObjectText.ShortTableName(table));
        if (_graph.Current(canonical) is not { } definition || fieldIndex < 0 || fieldIndex >= definition.Fields.Count
            || definition.Fields[fieldIndex].Reference is not { } reference)
        {
            return null;
        }

        var target = _graph.ResolveTableName(reference.Table);
        var name = ObjectBuilder.DisplayName(_loc.Get(order, ct), new ObjectId(target, [value]));
        var merged = _tables.Get(target, order, ct);
        var column = merged.FieldIndex(reference.Column);
        if (column < 0 && merged.KeyFields.Count > 0)
        {
            column = merged.KeyFields[0];
        }

        var rows = column < 0 ? [] : merged.FindByField(column, value);
        return rows.Count == 0
            ? new ValueDescription(target, value, name, null, null)
            : new ValueDescription(target, value, name, rows[0].Provenance.Source.Kind, rows[0].Provenance.Source.Name);
    }

    private static Explanation? FindExplanation(CategoryDefinition? category, string table, string field)
    {
        if (category is null)
        {
            return null;
        }

        var shortTable = ObjectText.ShortTableName(table);
        foreach (var explanation in category.Explanations)
        {
            if (string.Equals(ObjectText.ShortTableName(explanation.Table), shortTable, StringComparison.OrdinalIgnoreCase)
                && string.Equals(explanation.Field, field, StringComparison.OrdinalIgnoreCase))
            {
                return explanation;
            }
        }

        return null;
    }
}
