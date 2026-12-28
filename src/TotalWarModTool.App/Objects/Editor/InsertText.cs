using TotalWarModTool.Objects;

namespace TotalWarModTool.App;

/// <summary>
/// Pure text for what the object editor inserts: a rendered row with the indent of its section, a pasted block moved to the indent of its
/// target line, and the last line of the row block a new row goes below.
/// </summary>
internal static class InsertText
{
    /// <summary>
    /// Every line of <paramref name="lines"/> behind <paramref name="indentSpaces"/> spaces, joined with "\n". The cursor offset counts from the
    /// start of the text and stands in line CursorLine (clamped to the lines) behind the indent, CursorColumn characters in (clamped to the line).
    /// </summary>
    public static (string Text, int CursorOffset) Row(CandidateLines lines, int indentSpaces)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Lines.Count == 0)
        {
            return (string.Empty, 0);
        }

        var indent = new string(' ', indentSpaces);
        var cursorLine = Math.Clamp(lines.CursorLine, 0, lines.Lines.Count - 1);
        var offset = 0;
        for (var i = 0; i < cursorLine; i++)
        {
            offset += indent.Length + lines.Lines[i].Length + 1;
        }

        offset += indent.Length + Math.Clamp(lines.CursorColumn, 0, lines.Lines[cursorLine].Length);
        return (string.Join("\n", lines.Lines.Select(line => indent + line)), offset);
    }

    /// <summary>
    /// Pasted text for a target line with <paramref name="targetIndent"/>. Line endings become "\n". One line: trimmed at the start when it lands at
    /// the start of a line, otherwise unchanged. Several lines: the smallest indent of the non-empty lines (spaces and tabs) is the base; the first
    /// line stands at the cursor and loses its indent, the following lines get the target indent instead of the base, so that the depth of the block
    /// stays; empty lines stay empty.
    /// <paramref name="targetIsBlank"/>: the target line holds only blanks. Several lines then replace that line from its start (the caller widens
    /// the replaced range to it), so the first line gets the target indent like the others. On a blank line deeper than
    /// <see cref="ObjectText.RowIndentSpaces"/> (Enter behind a field line leaves one), a block whose base is at most that indent is a row block
    /// and goes to the row indent; on a shallower blank line the target indent stays, so a copied section keeps its head at the start of the line.
    /// A result with a line break is such a block.
    /// </summary>
    public static string Reindent(string pasted, string targetIndent, bool atLineStart, bool targetIsBlank = false)
    {
        ArgumentNullException.ThrowIfNull(pasted);
        ArgumentNullException.ThrowIfNull(targetIndent);
        var text = pasted.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        if (!text.Contains('\n', StringComparison.Ordinal))
        {
            return atLineStart ? text.TrimStart() : text;
        }

        var lines = text.Split('\n');
        var baseIndent = lines.Where(line => !string.IsNullOrWhiteSpace(line)).Select(IndentLength).DefaultIfEmpty(0).Min();
        if (targetIsBlank && baseIndent <= ObjectText.RowIndentSpaces && targetIndent.Length > ObjectText.RowIndentSpaces)
        {
            targetIndent = new string(' ', ObjectText.RowIndentSpaces);
        }

        lines[0] = (targetIsBlank ? targetIndent : string.Empty) + lines[0].TrimStart(' ', '\t');
        for (var i = 1; i < lines.Length; i++)
        {
            lines[i] = string.IsNullOrWhiteSpace(lines[i]) ? string.Empty : targetIndent + lines[i][baseIndent..];
        }

        return string.Join("\n", lines);
    }

    /// <summary>
    /// The last line (1-based) of the row block that starts at <paramref name="caretLine"/>: the lines below that stand deeper than a row line are
    /// the field lines of the row. A blank line between two such lines belongs to the row; a blank line before a shallower line or the end does not.
    /// </summary>
    /// <param name="lineAt">The text of a 1-based line; null behind the last line.</param>
    public static int LastLineOfRow(Func<int, string?> lineAt, int caretLine)
    {
        ArgumentNullException.ThrowIfNull(lineAt);
        var last = caretLine;
        for (var number = caretLine + 1; lineAt(number) is { } text; number++)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            if (text.Length - text.TrimStart(' ').Length <= ObjectText.RowIndentSpaces)
            {
                break;
            }

            last = number;
        }

        return last;
    }

    private static int IndentLength(string line) => line.Length - line.TrimStart(' ', '\t').Length;
}
