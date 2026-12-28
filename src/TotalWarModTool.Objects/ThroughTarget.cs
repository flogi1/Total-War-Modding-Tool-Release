namespace TotalWarModTool.Objects;

/// <summary>
/// The rules of a new row in a passed-through section (spec 5.5): the parent rows the block holds, the parent a row at a line belongs to
/// and the values a parent already has. Pure functions that read the parsed text, the view and the graph; a text with errors gives a
/// result too.
/// </summary>
public static class ThroughTarget
{
    /// <summary>
    /// The key values of the rows of the parent section of the parsed text, in text order, without trailing whitespace; no empty key and
    /// no key twice. Empty when the parent table does not have exactly one key field.
    /// </summary>
    public static IReadOnlyList<string> ParentKeys(ParsedObject parsed, ReferenceGraph graph, string parentTable, string parentField)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(parentTable);
        ArgumentNullException.ThrowIfNull(parentField);

        var keys = new List<string>();
        // The graph knows its tables by their full name only.
        var table = graph.ResolveTableName(ObjectText.ShortTableName(parentTable));
        var definition = graph.Current(table);
        var keyIndexes = graph.KeyFields(table);
        if (definition is null || keyIndexes.Count != 1)
        {
            return keys;
        }

        var keyName = definition.Fields[keyIndexes[0]].Name;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var section in parsed.Sections.Where(s => IsSection(s.SourceTable, s.FieldName, parentTable, parentField)))
        {
            foreach (var row in section.Rows)
            {
                var key = Find(row, keyName)?.Text.TrimEnd();
                if (!string.IsNullOrEmpty(key) && seen.Add(key))
                {
                    keys.Add(key);
                }
            }
        }

        return keys;
    }

    /// <summary>
    /// The parent a new row at the 1-based line belongs to. The nearest row of the passed-through section that starts at or above the line and
    /// names a parent decides, with the value it names: also one that is no parent row of the text, so that what was typed stays and the check
    /// reports it. A row without the parent field or with an empty value (half typed) is skipped. Without such a row the first parent row.
    /// Null when the text has no parent row.
    /// </summary>
    public static string? ParentAt(ParsedObject parsed, ThroughSection section, ReferenceGraph graph, int line)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(graph);

        var parents = ParentKeys(parsed, graph, section.ParentTable, section.ParentField);
        if (parents.Count == 0)
        {
            return null;
        }

        var value = parsed.Sections.Where(s => s.Through is not null && IsSection(s.SourceTable, s.FieldName, section.Table, section.FieldName))
            .SelectMany(s => s.Rows)
            .Where(r => r.Line <= line)
            .OrderByDescending(r => r.Line)
            .Select(r => Find(r, section.FieldName)?.Text.TrimEnd())
            .FirstOrDefault(text => !string.IsNullOrEmpty(text));
        return value ?? parents[0];
    }

    /// <summary>The values of candidateField in the rows of the section that belong to the parent, in the view or in the text.</summary>
    public static IReadOnlySet<string> PresentAt(ObjectView view, ParsedObject parsed, ThroughSection section, string candidateField, string parent)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(candidateField);
        ArgumentNullException.ThrowIfNull(parent);

        var wanted = parent.TrimEnd();
        var present = new HashSet<string>(StringComparer.Ordinal);

        void Count(string? parentValue, string? candidate)
        {
            if (!string.IsNullOrEmpty(candidate) && string.Equals(parentValue?.TrimEnd(), wanted, StringComparison.Ordinal))
            {
                present.Add(candidate);
            }
        }

        foreach (var row in view.Sections.Where(s => IsSection(s.SourceTable, s.FieldName, section.Table, section.FieldName)).SelectMany(s => s.Rows))
        {
            Count(Find(row, section.FieldName)?.Text, Find(row, candidateField)?.Text);
        }

        foreach (var row in parsed.Sections.Where(s => IsSection(s.SourceTable, s.FieldName, section.Table, section.FieldName)).SelectMany(s => s.Rows))
        {
            Count(Find(row, section.FieldName)?.Text, Find(row, candidateField)?.Text);
        }

        return present;
    }

    /// <summary>The same section: table and field without regard to case, the table with or without _tables.</summary>
    private static bool IsSection(string table, string field, string wantedTable, string wantedField) =>
        string.Equals(ObjectText.ShortTableName(table), ObjectText.ShortTableName(wantedTable), StringComparison.OrdinalIgnoreCase)
        && string.Equals(field, wantedField, StringComparison.OrdinalIgnoreCase);

    // A field typed twice in one row counts with its last entry, as in the diff.
    private static ParsedField? Find(ParsedRow row, string name) =>
        row.Fields.LastOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    private static FieldValue? Find(ObjectRow row, string name) =>
        row.Fields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
}
