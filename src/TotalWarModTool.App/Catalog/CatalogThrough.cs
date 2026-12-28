using TotalWarModTool.Catalog;
using TotalWarModTool.Objects;

namespace TotalWarModTool.App;

/// <summary>
/// What the catalog needs to know about a passed-through section at a caret line: the section, the parent a new row there belongs to (null when
/// the text has no parent row) and the candidate keys this parent has already. UnknownParent: the parent is what a row of the section names, and
/// no parent row of the text has this key (the user typed it; it stays, and the check reports it). ParentBeingTyped: such a parent that stands
/// on the caret line and that a key of a parent row of the text begins with, so it may be the start of that key. ParentEndsLine: nothing
/// follows that parent on its line yet.
/// </summary>
internal sealed record ThroughCaret(ThroughSection Section, string? Parent, IReadOnlySet<string> Present, bool UnknownParent = false,
    bool ParentBeingTyped = false, bool ParentEndsLine = false);

/// <summary>
/// Reads the parent at the caret and its present candidates for the catalog and the suggestion window. Pure: only the text, the view and the
/// graph, no table.
/// </summary>
internal static class CatalogThrough
{
    /// <summary>
    /// Null for a section that is not passed through. Parent is null when the text has no parent row; Present is then empty.
    /// </summary>
    /// <param name="line">The 1-based line of the caret in the text.</param>
    public static ThroughCaret? At(string text, ObjectView view, CategoryDefinition? category, ReferenceGraph graph, SectionKey section,
        string candidateField, int line)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(candidateField);
        if (ThroughSections.Find(category, graph, section.Table, section.FieldName) is not { } through)
        {
            return null;
        }

        var parsed = ObjectTextParser.Parse(text, view, category, graph);
        var parent = ThroughTarget.ParentAt(parsed, through, graph, line);
        if (parent is null)
        {
            return new ThroughCaret(through, null, new HashSet<string>(StringComparer.Ordinal));
        }

        var keys = ThroughTarget.ParentKeys(parsed, graph, through.ParentTable, through.ParentField);
        var unknown = !keys.Contains(parent, StringComparer.Ordinal);
        var typed = unknown && keys.Any(key => key.StartsWith(parent, StringComparison.Ordinal)) && RowAtLineNames(parsed, through, line, parent);
        return new ThroughCaret(through, parent, ThroughTarget.PresentAt(view, parsed, through, candidateField, parent), unknown, typed,
            typed && LineEndsWith(text, line, parent));
    }

    // Whether the 1-based line of the text ends with the value, whitespace behind it aside.
    private static bool LineEndsWith(string text, int line, string value)
    {
        var lines = text.Split('\n');
        return line >= 1 && line <= lines.Length && lines[line - 1].TrimEnd().EndsWith(value, StringComparison.Ordinal);
    }

    // Whether the parent field of a row of the passed-through section stands on the line and names this parent.
    private static bool RowAtLineNames(ParsedObject parsed, ThroughSection through, int line, string parent) =>
        parsed.Sections
            .Where(section => section.Through is not null
                && string.Equals(ObjectText.ShortTableName(section.SourceTable), ObjectText.ShortTableName(through.Table), StringComparison.OrdinalIgnoreCase)
                && string.Equals(section.FieldName, through.FieldName, StringComparison.OrdinalIgnoreCase))
            .SelectMany(section => section.Rows)
            .Select(row => row.Fields.LastOrDefault(field => string.Equals(field.Name, through.FieldName, StringComparison.OrdinalIgnoreCase)))
            .Any(field => field is not null && field.Line == line && string.Equals(field.Text.TrimEnd(), parent, StringComparison.Ordinal));

    /// <summary>The title of the section whose rows the rows of the passed-through section hang on: the title of its rule, or its short table name.</summary>
    public static string ParentTitle(ThroughSection through, CategoryDefinition? category, Func<string, string> translateTitle)
    {
        ArgumentNullException.ThrowIfNull(through);
        ArgumentNullException.ThrowIfNull(translateTitle);
        var title = ObjectText.RuleFor(category, through.ParentTable, through.ParentField)?.TitleKey is { } key
            ? translateTitle(key)
            : ObjectText.ShortTableName(through.ParentTable);
        return MessageText.EscapeControlCharacters(title);
    }

    /// <summary>
    /// What the catalog says at the caret: <see cref="UnknownParentNotice"/>, but nothing while the parent is being typed on the caret line
    /// (<see cref="ThroughCaret.ParentBeingTyped"/>), so the notice does not flash up on the way to a key the text has. Typing means: nothing
    /// follows the parent on its line yet, or the caret rested in the parent field. Once something follows it (the candidate field of the row
    /// head, where an insert writes) and the caret is not reported in the parent field, the user is done with it, and the notice is said.
    /// </summary>
    /// <param name="caretField">The name of the value field the caret stands in, as the editor last reported it; null when it reported none.
    /// It reports after the caret rested, and none for the candidate value of a row head without field lines (<see cref="CaretValue.At"/>).</param>
    public static string? CatalogNotice(ThroughCaret? through, CategoryDefinition? category, Func<string, string> translateTitle, AppTexts texts,
        string? caretField) =>
        through is { ParentBeingTyped: true }
        && (through.ParentEndsLine || string.Equals(caretField, through.Section.FieldName, StringComparison.OrdinalIgnoreCase))
            ? null
            : UnknownParentNotice(through, category, translateTitle, texts);

    /// <summary>
    /// What the suggestion window says, and the catalog through <see cref="CatalogNotice"/>, before a row is inserted under a parent the text
    /// does not have; null when there is nothing to say (no passed-through section, no parent, or a parent row of the text).
    /// </summary>
    public static string? UnknownParentNotice(ThroughCaret? through, CategoryDefinition? category, Func<string, string> translateTitle, AppTexts texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        return through is { UnknownParent: true, Parent: { } parent }
            ? texts.CatalogNoticeUnknownParent(ParentTitle(through.Section, category, translateTitle), MessageText.EscapeControlCharacters(parent))
            : null;
    }
}
