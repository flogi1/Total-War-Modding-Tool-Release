using TotalWarModTool.Objects;

namespace TotalWarModTool.Catalog;

/// <summary>
/// The suggestions for the parent field of a passed-through section (spec 5.6): the parent rows of the text block, not every row of the
/// parent table. Pure: reads the text, the view and the graph, no table.
/// </summary>
public static class ThroughSuggestions
{
    /// <summary>
    /// The keys of the parent rows of the text, in text order, when fieldName is the parent field of a confirmed passed-through section
    /// (empty when the text has no parent row). Null for every other field, so the caller takes the ordinary suggestions.
    /// </summary>
    public static Suggestions? ForParentField(CategoryDefinition? category, ReferenceGraph graph, SectionKey? section, string fieldName,
        string text, ObjectView view)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(fieldName);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(view);

        var through = section is null ? null : ThroughSections.Find(category, graph, section.Table, section.FieldName);
        if (through is null || !string.Equals(through.FieldName, fieldName, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var parsed = ObjectTextParser.Parse(text, view, category, graph);
        var keys = ThroughTarget.ParentKeys(parsed, graph, through.ParentTable, through.ParentField);
        return new Suggestions(SuggestionKind.Reference, keys.Select(key => new Suggestion(key, null, null)).ToList());
    }
}
