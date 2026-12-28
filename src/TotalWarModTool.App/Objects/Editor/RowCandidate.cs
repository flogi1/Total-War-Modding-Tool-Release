using TotalWarModTool.Objects;
using TotalWarModTool.Schema;

namespace TotalWarModTool.App;

/// <summary>Reads the candidate key of the row a block line belongs to (spec Vorbelegen 5.5). Pure over the lines.</summary>
internal static class RowCandidate
{
    /// <summary>
    /// The value of the candidate field of the rule in the row of <paramref name="line"/>: from its row head (the nearest line above, or the line
    /// itself, no deeper than a row line) to the last line of the row. Null when the line belongs to no row, the rule has no candidates, or the
    /// value is empty or missing.
    /// </summary>
    /// <param name="lineAt">The text of a 1-based line; null outside the document.</param>
    public static string? KeyAt(Func<int, string?> lineAt, int line, TableDefinition definition, SectionRule rule)
    {
        ArgumentNullException.ThrowIfNull(lineAt);
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(rule);
        if (rule.Candidates is not { } candidates)
        {
            return null;
        }

        var fieldIndex = -1;
        for (var i = 0; i < definition.Fields.Count && fieldIndex < 0; i++)
        {
            if (string.Equals(definition.Fields[i].Name, candidates.FieldName, StringComparison.OrdinalIgnoreCase))
            {
                fieldIndex = i;
            }
        }

        var head = line;
        while (lineAt(head) is { } text && (string.IsNullOrWhiteSpace(text) || Indent(text) > ObjectText.RowIndentSpaces))
        {
            head--;
        }

        // A line at indent 0 is the head line or a section head: no row.
        if (fieldIndex < 0 || lineAt(head) is not { } headText || Indent(headText) == 0)
        {
            return null;
        }

        var last = InsertText.LastLineOfRow(lineAt, head);
        for (var number = head; number <= last; number++)
        {
            if (lineAt(number) is { } text && ValueOf(text, fieldIndex, definition, rule) is { } value)
            {
                return value.Length == 0 ? null : value;
            }
        }

        return null;
    }

    // The value of the field on the line, found by asking every column; null when the line does not carry the field.
    private static string? ValueOf(string text, int fieldIndex, TableDefinition definition, SectionRule rule)
    {
        for (var column = 0; column <= text.Length; column++)
        {
            if (ObjectText.FieldAt(text, column, definition, rule) is { } hit && hit.FieldIndex == fieldIndex)
            {
                return text.Substring(hit.ValueStart, hit.ValueLength).Trim();
            }
        }

        return null;
    }

    private static int Indent(string text) => text.Length - text.TrimStart(' ', '\t').Length;
}
