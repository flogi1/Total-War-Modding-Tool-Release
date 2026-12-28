using ICSharpCode.AvalonEdit.Document;
using TotalWarModTool.Catalog;
using TotalWarModTool.Objects;

namespace TotalWarModTool.App;

/// <summary>A change of one line: Length characters from the column Start become Text; the caret goes CursorOffset characters behind Start.</summary>
internal sealed record LineFill(int Start, int Length, string Text, int CursorOffset);

/// <summary>A catalog insert at the caret: Fill fills the caret line with the first candidate (null when it does not), Below go below its row block.</summary>
internal sealed record CandidateFillPlan(LineFill? Fill, IReadOnlyList<CandidateInsert> Below);

/// <summary>
/// Where a catalog insert writes (spec 5.7). The caret line is read with the rules of the typing suggestions (<see cref="CaretFieldResolver"/>).
/// An empty value of the candidate field takes the key of the first candidate when field lines stand below the line, otherwise (a row head without
/// field lines, <see cref="IsRowHeadWithoutFieldLines"/>) the whole row. A typed value on such a row head is replaced by the whole row when the
/// rendered row has field lines; a typed value elsewhere, or one whose row is the head alone, stays. A line that holds no row yet (a new row of the
/// candidate field) gets the head of its row when field lines stand below it, otherwise the whole row, as the typed suggestion writes it. Anything
/// else leaves the line alone: every candidate goes below. The caret then stands on a row with field lines or a complete row, so one double-click
/// after another adds one row each.
/// </summary>
internal static class CandidateFill
{
    /// <param name="lineAt">The text of a 1-based document line; null behind the last line.</param>
    /// <param name="column">0-based caret column in the caret line.</param>
    /// <param name="caret">The caret line and the section it belongs to (<see cref="CaretSection"/>).</param>
    public static CandidateFillPlan Plan(IReadOnlyList<CandidateInsert> candidates, Func<int, string?> lineAt, int column, CaretPosition caret,
        ObjectView view, CategoryDefinition? category, ReferenceGraph graph)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(lineAt);
        ArgumentNullException.ThrowIfNull(caret);
        if (candidates.Count == 0 || lineAt(caret.Line) is not { } lineText
            || Fill(candidates[0], lineText, lineAt, column, caret, view, category, graph) is not { } fill)
        {
            return new CandidateFillPlan(null, candidates);
        }

        return new CandidateFillPlan(fill, candidates.Skip(1).ToList());
    }

    /// <summary>The whole line, its indent included, replaced by the rendered row at row indent; the caret where the row wants it.</summary>
    public static LineFill WholeRow(string lineText, CandidateLines lines)
    {
        ArgumentNullException.ThrowIfNull(lineText);
        var (text, cursorOffset) = InsertText.Row(lines, ObjectText.RowIndentSpaces);
        return new LineFill(0, lineText.Length, text, cursorOffset);
    }

    /// <summary>
    /// Whether the caret line is a row head that has no field lines: the value of the candidate field of its section, on a line no deeper than a row
    /// line or, deeper, a line that reads as the section's sentence (a row started where Enter behind a field line left its indent), with no field
    /// line below it. Such a line takes the whole rendered row, from the catalog and from the typed suggestion alike.
    /// </summary>
    /// <param name="lineAt">The text of a 1-based document line; null behind the last line.</param>
    /// <param name="caretLine">The 1-based number of <paramref name="lineText"/>.</param>
    /// <param name="rule">The rule of the section of the line; null when it has none.</param>
    public static bool IsRowHeadWithoutFieldLines(string lineText, Func<int, string?> lineAt, int caretLine, CaretField field, SectionRule? rule)
    {
        ArgumentNullException.ThrowIfNull(lineText);
        ArgumentNullException.ThrowIfNull(lineAt);
        ArgumentNullException.ThrowIfNull(field);
        return rule?.Candidates is { } candidates
            && field.Kind == CaretFieldKind.Value
            && string.Equals(field.FieldName, candidates.FieldName, StringComparison.OrdinalIgnoreCase)
            && (lineText.Length - lineText.TrimStart(' ', '\t').Length <= ObjectText.RowIndentSpaces || CaretFieldResolver.IsSentenceLine(lineText, rule))
            && InsertText.LastLineOfRow(lineAt, caretLine) == caretLine;
    }

    /// <summary>
    /// The field <see cref="CaretFieldResolver"/> read on the line, or null when the line is a sentence line deeper than a row line that is no row
    /// head without field lines: it stands inside the block of the row above it, so it has no field for the catalog, the typed suggestions and the
    /// hover, as for any other line inside a row. Every other field is returned unchanged.
    /// </summary>
    /// <param name="lineAt">The text of a 1-based document line; null behind the last line.</param>
    /// <param name="caretLine">The 1-based number of <paramref name="lineText"/>.</param>
    public static CaretField? OutsideRowBlock(CaretField? field, string lineText, Func<int, string?> lineAt, int caretLine, CategoryDefinition? category)
    {
        ArgumentNullException.ThrowIfNull(lineText);
        ArgumentNullException.ThrowIfNull(lineAt);
        if (field?.Section is not { } section || lineText.Length - lineText.TrimStart(' ', '\t').Length <= ObjectText.RowIndentSpaces)
        {
            return field;
        }

        var rule = ObjectText.RuleFor(category, section.Table, section.FieldName);
        return !CaretFieldResolver.IsSentenceLine(lineText, rule) || IsRowHeadWithoutFieldLines(lineText, lineAt, caretLine, field, rule) ? field : null;
    }

    /// <summary>Performs the fill on the document line; returns the document offset the caret goes to.</summary>
    public static int Apply(TextDocument document, DocumentLine line, LineFill fill)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(fill);
        var start = line.Offset + fill.Start;
        document.Replace(start, fill.Length, fill.Text);
        return start + fill.CursorOffset;
    }

    private static LineFill? Fill(CandidateInsert candidate, string lineText, Func<int, string?> lineAt, int column, CaretPosition caret, ObjectView view,
        CategoryDefinition? category, ReferenceGraph graph)
    {
        if (OutsideRowBlock(CaretFieldResolver.Resolve(lineText, column, caret, view, category, graph), lineText, lineAt, caret.Line, category)
                is not { Section: { } section } field
            || !string.Equals(field.FieldName, candidate.FieldName, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        switch (field.Kind)
        {
            case CaretFieldKind.Value:
                // A row head nothing of its row stands below takes the whole row; with field lines below, the key goes into an empty place. A typed
                // value is replaced only by a row that brings field lines: then the caret stands on a row with field lines, and the next insert
                // goes below it. A typed value that would get the head alone stays, and the row goes below.
                var rowHead = IsRowHeadWithoutFieldLines(lineText, lineAt, caret.Line, field, ObjectText.RuleFor(category, section.Table, section.FieldName));
                if (rowHead && candidate.Lines.Lines.Count > (field.Length == 0 ? 0 : 1))
                {
                    return WholeRow(lineText, candidate.Lines);
                }

                return field.Length == 0 ? new LineFill(field.Start, 0, candidate.Key, candidate.Key.Length) : null;
            case CaretFieldKind.NewRow when candidate.Lines.Lines.Count > 0:
                // Field lines below belong to the row being written: they stay, the row gets its head only.
                if (InsertText.LastLineOfRow(lineAt, caret.Line) == caret.Line)
                {
                    return WholeRow(lineText, candidate.Lines);
                }

                var head = new string(' ', ObjectText.RowIndentSpaces) + candidate.Lines.Lines[0];
                return new LineFill(0, lineText.Length, head, ValueEnd(head, field, section, category, graph));
            default:
                return null;
        }
    }

    // The end of the candidate field's value on the new head; the end of the head when the head does not carry it.
    private static int ValueEnd(string head, CaretField field, SectionKey section, CategoryDefinition? category, ReferenceGraph graph)
    {
        if (graph.Current(field.Table) is { } definition)
        {
            var rule = ObjectText.RuleFor(category, section.Table, section.FieldName);
            for (var column = 0; column <= head.Length; column++)
            {
                if (ObjectText.FieldAt(head, column, definition, rule) is { } hit && hit.FieldIndex == field.FieldIndex)
                {
                    return hit.ValueStart + hit.ValueLength;
                }
            }
        }

        return head.Length;
    }
}
