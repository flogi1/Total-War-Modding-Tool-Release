using TotalWarModTool.Schema;

namespace TotalWarModTool.Objects;

/// <summary>
/// The field whose value holds a column of a block line. Name is the field's name as the table spells it, FieldIndex its index in the table's
/// fields. ValueStart indexes the line as given (indent included); ValueLength is 0 for an empty value.
/// </summary>
public sealed record FieldHit(string Name, int FieldIndex, int ValueStart, int ValueLength);

/// <summary>The field whose name holds a column of a block line, in the list form. NameStart indexes the line as given (indent included).</summary>
public sealed record FieldNameHit(string Name, int FieldIndex, int NameStart, int NameLength);

public static partial class ObjectText
{
    /// <summary>
    /// The field whose value holds the 0-based column of lineText, null when the column is on a name, an equals sign, the fixed text of a
    /// sentence pattern, before the first field, or the field is not one of definition. A column right at the end of a value is inside it,
    /// also for an empty value. A sentence rule with a valid pattern reads the line as that sentence; without one (no rule, a list rule, a
    /// broken pattern) the line is read as "name = value  name2 = value", split where the parser splits a row head. The caller passes only
    /// lines that carry fields (no object head, no section head).
    /// </summary>
    public static FieldHit? FieldAt(string lineText, int column, TableDefinition definition, SectionRule? rule)
    {
        ArgumentNullException.ThrowIfNull(lineText);
        ArgumentNullException.ThrowIfNull(definition);

        // The parser strips the indent the same way before it reads a line.
        var indent = IndentOf(lineText);
        var content = lineText[indent..];
        return rule is { Mode: SectionMode.Sentence, Pattern: { } pattern } && TryParsePattern(pattern, out var parts)
            ? SentenceFieldAt(content, indent, column, parts, definition)
            : ListFieldAt(lineText, content, column, definition);
    }

    /// <summary>
    /// True when rule is a sentence rule with a valid pattern and the line (indent stripped like FieldAt does) reads as that sentence; false for
    /// no rule, a list rule, a broken pattern and a line that does not fit.
    /// </summary>
    public static bool MatchesSentence(string lineText, SectionRule? rule)
    {
        ArgumentNullException.ThrowIfNull(lineText);

        return rule is { Mode: SectionMode.Sentence, Pattern: { } pattern }
            && TryParsePattern(pattern, out var parts)
            && LineGrammar.TryMatchPatternSpans(parts, lineText[IndentOf(lineText)..], out _);
    }

    private static FieldHit? SentenceFieldAt(string content, int indent, int column, IReadOnlyList<PatternPart> parts, TableDefinition definition)
    {
        if (!LineGrammar.TryMatchPatternSpans(parts, content, out var spans))
        {
            return null;
        }

        foreach (var (name, start, length) in spans)
        {
            if (Holds(indent + start, length, column))
            {
                return HitFor(definition, name, indent + start, length);
            }
        }

        return null;
    }

    /// <summary>
    /// The field whose name holds the 0-based column of lineText, read in the list form ("name = value  name2 = value") like FieldAt reads a line
    /// without a sentence rule. Null on an equals sign, a value, the indent, a sentence line without "=", and a name that is no field of definition.
    /// </summary>
    public static FieldNameHit? FieldNameAt(string lineText, int column, TableDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(lineText);
        ArgumentNullException.ThrowIfNull(definition);

        foreach (var (name, nameStart, _, _) in ListAssignments(lineText, lineText[IndentOf(lineText)..], definition))
        {
            if (column >= nameStart && column < nameStart + name.Length)
            {
                return IndexOfField(definition, name) is var index and >= 0 ? new FieldNameHit(definition.Fields[index].Name, index, nameStart, name.Length) : null;
            }
        }

        return null;
    }

    private static FieldHit? ListFieldAt(string lineText, string content, int column, TableDefinition definition)
    {
        foreach (var (name, _, start, length) in ListAssignments(lineText, content, definition))
        {
            if (Holds(start, length, column))
            {
                return HitFor(definition, name, start, length);
            }
        }

        return null;
    }

    /// <summary>
    /// The assignments of a list line, split where the parser splits a row head (ObjectTextParser.ParseListHead); the content is not trimmed, so a
    /// space after the last '=' is not part of the value. All positions index lineText, of which content is a suffix.
    /// </summary>
    private static IEnumerable<(string Name, int NameStart, int ValueStart, int ValueLength)> ListAssignments(string lineText, string content, TableDefinition definition)
    {
        var rest = content;
        while (LineGrammar.TryAssignment(rest, out var name, out var value))
        {
            var split = LineGrammar.FindNextField(value, definition);
            // rest and value are suffixes of the line, so their starts are the line length minus their own.
            yield return (name, lineText.Length - rest.Length, lineText.Length - value.Length, split is null ? value.TrimEnd().Length : split.Value.End);

            if (split is null)
            {
                yield break;
            }

            rest = value[split.Value.Next..];
        }
    }

    private static int IndentOf(string lineText)
    {
        var indent = 0;
        while (indent < lineText.Length && lineText[indent] is ' ' or '\t')
        {
            indent++;
        }

        return indent;
    }

    private static bool Holds(int start, int length, int column) => column >= start && column <= start + length;

    private static FieldHit? HitFor(TableDefinition definition, string name, int start, int length) =>
        IndexOfField(definition, name) is var index and >= 0 ? new FieldHit(definition.Fields[index].Name, index, start, length) : null;

    private static int IndexOfField(TableDefinition definition, string name)
    {
        for (var i = 0; i < definition.Fields.Count; i++)
        {
            if (string.Equals(definition.Fields[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }
}
