using ICSharpCode.AvalonEdit.Document;
using TotalWarModTool.Catalog;
using TotalWarModTool.Objects;

namespace TotalWarModTool.App;

/// <summary>
/// The section a document line of an object editor belongs to. An intact line knows it from the block; any other line (typed, edited, or the
/// blank line between two rows) looks upward for the nearest section head and reads its token through the reference graph.
/// </summary>
internal static class CaretSection
{
    /// <param name="line">1-based document line.</param>
    /// <param name="graph">Null when the stores are not made: then only intact lines resolve.</param>
    /// <param name="category">The category of the object; without it a typed line of a passed-through section resolves to no section.</param>
    public static CaretPosition Resolve(TextDocument document, int line, BlockLineMap? map, ObjectView? view, ReferenceGraph? graph,
        CategoryDefinition? category)
    {
        ArgumentNullException.ThrowIfNull(document);
        var none = new CaretPosition(line, null, false);
        if (line <= 1 || line > document.LineCount || view is null)
        {
            return none;
        }

        if (map?.IntactLineAt(line) is { } baseline)
        {
            if (baseline.Section is { } index && index < view.Sections.Count)
            {
                var section = view.Sections[index];
                return new CaretPosition(line, new SectionKey(section.SourceTable, section.FieldName), baseline.Kind == BlockLineKind.SectionHead);
            }

            // The blank line between two row blocks stands inside its section; every other intact line is outside one.
            if (baseline.Kind != BlockLineKind.Blank || baseline.Indent == 0)
            {
                return none;
            }
        }

        if (HeadAbove(document, line) is not { } head)
        {
            return none;
        }

        return SectionOf(head.Token, view, graph, category) is { } key ? new CaretPosition(line, key, head.Line == line) : none;
    }

    // The nearest line at or above the given one, below the object head, that is not indented, has content and no "=": a section head.
    private static (int Line, string Token)? HeadAbove(TextDocument document, int line)
    {
        for (var number = line; number > 1; number--)
        {
            var text = document.GetText(document.GetLineByNumber(number));
            var token = text.Trim();
            if (token.Length > 0 && !char.IsWhiteSpace(text[0]) && !token.Contains('=', StringComparison.Ordinal))
            {
                return (number, token);
            }
        }

        return null;
    }

    // "table" or "table.field", read like ObjectText.RenderSectionHead writes it: a table that points at the root once needs no field; with more
    // references the token names the field, or the one section of the view that has rows decides. A table without a reference to the root is
    // known only as a passed-through section of the category.
    private static SectionKey? SectionOf(string token, ObjectView view, ReferenceGraph? graph, CategoryDefinition? category)
    {
        if (graph is null)
        {
            return null;
        }

        var dot = token.IndexOf('.', StringComparison.Ordinal);
        var table = graph.ResolveTableName(ObjectText.ShortTableName(dot < 0 ? token : token[..dot]));
        var references = graph.Incoming(view.Id.Table)
            .Where(reference => string.Equals(reference.SourceTable, table, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var field = dot < 0 ? null : token[(dot + 1)..];
        if (references.Count == 0)
        {
            // A passed-through section: its rows point at a row of another section of the object, not at the root.
            return ThroughSections.Find(category, graph, table, field) is { } found ? new SectionKey(found.Table, found.FieldName) : null;
        }

        if (field is not null)
        {
            var named = references.FirstOrDefault(reference => string.Equals(reference.FieldName, field, StringComparison.OrdinalIgnoreCase));
            return named is null ? null : new SectionKey(table, named.FieldName);
        }

        if (references.Count == 1)
        {
            return new SectionKey(table, references[0].FieldName);
        }

        var filled = references
            .Where(reference => view.Sections.Any(section => section.Rows.Count > 0
                && string.Equals(section.SourceTable, table, StringComparison.OrdinalIgnoreCase)
                && string.Equals(section.FieldName, reference.FieldName, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        return filled.Count == 1 ? new SectionKey(table, filled[0].FieldName) : null;
    }
}
