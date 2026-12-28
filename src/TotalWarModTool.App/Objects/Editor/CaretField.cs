using TotalWarModTool.Catalog;
using TotalWarModTool.Objects;
using TotalWarModTool.Schema;

namespace TotalWarModTool.App;

/// <summary>What stands under the caret of a block line: the value of a field, its name, or a row that is not written yet.</summary>
internal enum CaretFieldKind
{
    Value,
    Name,
    NewRow,
}

/// <summary>
/// The field under a column of a block line. Start and Length index the line (Name: the name, Value: the value, NewRow: the typed text after the
/// indent). Table is the canonical table of the field, Section the section of the line, null for a field of the root row.
/// </summary>
internal sealed record CaretField(CaretFieldKind Kind, string Table, int FieldIndex, string FieldName, int Start, int Length, SectionKey? Section);

/// <summary>
/// Reads which field, value, name or new row stands under a column of a line of an object block. A line of a section is a new row when it is
/// empty or, at any indent, holds no "=" and fits neither a field nor the section's sentence; a line that fits the sentence reads as a sentence row at
/// any indent (a complete one gives nothing on its fixed text), and on a line deeper than a row line the start of a field name of the section gives
/// nothing (the name is being typed).
/// </summary>
internal static class CaretFieldResolver
{
    /// <param name="lineText">The text of the line as it stands in the editor.</param>
    /// <param name="column">0-based column in <paramref name="lineText"/>.</param>
    /// <param name="caret">The line and the section it belongs to (<see cref="CaretSection"/>).</param>
    public static CaretField? Resolve(string lineText, int column, CaretPosition caret, ObjectView view, CategoryDefinition? category, ReferenceGraph graph)
    {
        ArgumentNullException.ThrowIfNull(lineText);
        ArgumentNullException.ThrowIfNull(caret);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(graph);

        if (caret.Line <= 1 || caret.OnSectionHead)
        {
            return null;
        }

        if (caret.Section is not { } section)
        {
            var rootTable = graph.ResolveTableName(view.Id.Table);
            return graph.Current(rootTable) is { } root ? Read(lineText, column, rootTable, root, null, null) : null;
        }

        if (graph.Current(section.Table) is not { } definition)
        {
            return null;
        }

        var rule = ObjectText.RuleFor(category, section.Table, section.FieldName);
        var indent = IndentOf(lineText);
        var content = lineText[indent..];
        // A row line reads as the section's sentence for a value, and so does a deeper line without "=" that fits the sentence (a row started
        // behind a field line, where Enter left the indent of the field line); any other deeper line is a field line of the row above it.
        // A new row is an empty line or a text without "=" that fits nothing, at any indent (Enter behind a field line indents the new line like the
        // field line). A complete sentence row is never one, at any indent; with the caret on its fixed text it has no field.
        var rowRule = indent <= ObjectText.RowIndentSpaces || IsSentenceLine(lineText, rule) ? rule : null;
        if (content.Trim().Length == 0
            || (!content.Contains('=', StringComparison.Ordinal)
                && ObjectText.FieldAt(lineText, column, definition, rowRule) is null && !ObjectText.MatchesSentence(lineText, rule)))
        {
            // On a field line the start of a field name is the name being typed ("    val" on the way to "value = "), not a row.
            return indent > ObjectText.RowIndentSpaces && StartsFieldName(content.Trim(), definition)
                ? null
                : NewRow(content, indent, section, definition, rule, graph);
        }

        return Read(lineText, column, section.Table, definition, rowRule, section);
    }

    /// <summary>
    /// Whether the value of the field on the line is empty. For a value hit that is its length; for a name hit the value that follows the name is
    /// found with <see cref="ObjectText.FieldAt"/> in the list form (the form <see cref="ObjectText.FieldNameAt"/> reads), so both use the same split.
    /// </summary>
    public static bool ValueIsEmpty(string lineText, CaretField field, TableDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(lineText);
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(definition);

        if (field.Kind != CaretFieldKind.Name)
        {
            return field.Length == 0;
        }

        // The first value of this field behind its name; the split never puts a value of the field before its own name.
        for (var column = field.Start + field.Length; column <= lineText.Length; column++)
        {
            if (ObjectText.FieldAt(lineText, column, definition, null) is { } hit && hit.FieldIndex == field.FieldIndex && hit.ValueStart >= field.Start + field.Length)
            {
                return hit.ValueLength == 0;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the line, at any indent, is a sentence row of the section: no "=" (that is a field line) and it reads as the sentence of
    /// <paramref name="rule"/>. False for a section without a sentence rule.
    /// </summary>
    public static bool IsSentenceLine(string lineText, SectionRule? rule)
    {
        ArgumentNullException.ThrowIfNull(lineText);
        return !lineText.Contains('=', StringComparison.Ordinal) && ObjectText.MatchesSentence(lineText, rule);
    }

    private static CaretField? Read(string lineText, int column, string table, TableDefinition definition, SectionRule? rule, SectionKey? section)
    {
        if (ObjectText.FieldNameAt(lineText, column, definition) is { } name)
        {
            return new CaretField(CaretFieldKind.Name, table, name.FieldIndex, name.Name, name.NameStart, name.NameLength, section);
        }

        return ObjectText.FieldAt(lineText, column, definition, rule) is { } value
            ? new CaretField(CaretFieldKind.Value, table, value.FieldIndex, value.Name, value.ValueStart, value.ValueLength, section)
            : null;
    }

    // A row that is not (completely) written: its key goes into the section's candidate field.
    private static CaretField? NewRow(string content, int indent, SectionKey section, TableDefinition definition, SectionRule? rule, ReferenceGraph graph)
    {
        if (section.FieldName is not { } sectionField)
        {
            return null;
        }

        // The junction rule of ObjectTextParser: the first reference field other than the one that points at the object.
        var candidate = rule?.Candidates?.FieldName
            ?? (graph.IsJunction(section.Table)
                ? definition.Fields.FirstOrDefault(f => f.Reference is not null && !string.Equals(f.Name, sectionField, StringComparison.OrdinalIgnoreCase))?.Name
                : null);
        if (candidate is null)
        {
            return null;
        }

        for (var i = 0; i < definition.Fields.Count; i++)
        {
            if (string.Equals(definition.Fields[i].Name, candidate, StringComparison.OrdinalIgnoreCase))
            {
                return new CaretField(CaretFieldKind.NewRow, section.Table, i, definition.Fields[i].Name, indent, content.Trim().Length, section);
            }
        }

        return null;
    }

    private static bool StartsFieldName(string text, TableDefinition definition) =>
        text.Length > 0 && definition.Fields.Any(f => f.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase));

    private static int IndentOf(string lineText)
    {
        var indent = 0;
        while (indent < lineText.Length && lineText[indent] is ' ' or '\t')
        {
            indent++;
        }

        return indent;
    }
}
