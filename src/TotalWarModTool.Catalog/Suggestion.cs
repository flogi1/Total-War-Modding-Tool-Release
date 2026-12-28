using TotalWarModTool.Objects;

namespace TotalWarModTool.Catalog;

/// <summary>What can be typed into a field (spec 5.5): nothing, a key of the referenced table, one of the few values of a text column, or a bool.</summary>
public enum SuggestionKind
{
    None,
    Reference,
    Values,
    Bool,
}

/// <summary>
/// One typing suggestion. Text is what gets typed. Detail is the loc name of a referenced row or the number of rows that hold a value; null
/// when there is none. Source is where a referenced row comes from; null for values and bools. SourceName
/// is the name of that source (the pack file or the project); null for values and bools.
/// </summary>
public sealed record Suggestion(string Text, string? Detail, SourceKind? Source, string? SourceName = null);

/// <summary>The suggestions for one field, in the order to show them.</summary>
public sealed record Suggestions(SuggestionKind Kind, IReadOnlyList<Suggestion> Items)
{
    /// <summary>No suggestions: the field takes free text, a number, a colour or its own key.</summary>
    public static readonly Suggestions None = new(SuggestionKind.None, []);
}
