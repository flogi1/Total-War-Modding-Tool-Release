using TotalWarModTool.Catalog;
using TotalWarModTool.Objects;
using TotalWarModTool.Schema;

namespace TotalWarModTool.App;

/// <summary>The lines of the tool tips over a field name and over a reference value (spec 5.6). Pure.</summary>
public static class AssistText
{
    /// <summary>
    /// The lines for a field: its name and type, whether it is a key, the column it points to, sample values, the explanation of the category
    /// (marked as unverified when it is not certain) and, for an integer key the user left empty, that Apply assigns a key.
    /// </summary>
    /// <param name="valueIsEmpty">The value of the field in the line is empty.</param>
    /// <param name="translate">Turns the text key of an explanation into its text.</param>
    public static IReadOnlyList<string> FieldLines(FieldDescription description, bool valueIsEmpty, Func<string, string> translate, AppTexts texts)
    {
        ArgumentNullException.ThrowIfNull(description);
        ArgumentNullException.ThrowIfNull(translate);
        ArgumentNullException.ThrowIfNull(texts);

        var lines = new List<string> { texts.AssistFieldHead(description.Name, description.Type.ToString()) };
        if (description.IsKey)
        {
            lines.Add(texts.AssistFieldKey);
        }

        if (description.ReferenceTable is { } table)
        {
            lines.Add(texts.AssistFieldReference(ObjectText.ShortTableName(table), description.ReferenceColumn ?? string.Empty));
        }

        if (description.SampleValues.Count > 0)
        {
            lines.Add(texts.AssistFieldValues(string.Join(", ", description.SampleValues)));
        }

        if (description.Explanation is { } explanation)
        {
            var text = translate(explanation.TextKey);
            lines.Add(explanation.Certain ? text : text + " " + texts.AssistFieldUnverified);
        }

        if (description.IsKey && (description.Type is FieldType.I32 or FieldType.I64) && description.ReferenceTable is null && valueIsEmpty)
        {
            lines.Add(texts.AssistFieldOpenKey);
        }

        return lines;
    }

    /// <summary>
    /// The lines for a reference value: its name from the loc (with <paramref name="withName"/> and when there is one), the row it points to and
    /// the source of that row, or that no row holds the value.
    /// </summary>
    public static IReadOnlyList<string> ValueLines(ValueDescription description, bool withName, AppTexts texts)
    {
        ArgumentNullException.ThrowIfNull(description);
        ArgumentNullException.ThrowIfNull(texts);

        var lines = new List<string>();
        if (withName && !string.IsNullOrEmpty(description.Name))
        {
            lines.Add(description.Name);
        }

        lines.Add(texts.AssistValueRow(ObjectText.ShortTableName(description.Table), description.Key));
        lines.Add(description.Source is { } source
            ? texts.AssistValueSource(SourceText(source, texts), description.PackName ?? string.Empty)
            : texts.AssistValueMissing);
        return lines;
    }

    /// <summary>
    /// The line on how a template field spreads over the rows of the candidate (spec Vorbelegen 5.5): the most common value (an empty one as ""),
    /// how often it occurs, the number of rows, and the range for a number field.
    /// </summary>
    public static string TemplateLine(FieldStats stats, AppTexts texts)
    {
        ArgumentNullException.ThrowIfNull(stats);
        ArgumentNullException.ThrowIfNull(texts);
        var value = stats.MostCommon.Length == 0 ? "\"\"" : MessageText.EscapeControlCharacters(stats.MostCommon);
        return stats is { Min: { } min, Max: { } max }
            ? texts.AssistTemplateNumber(value, stats.MostCommonCount, stats.Rows, min, max)
            : texts.AssistTemplateText(value, stats.MostCommonCount, stats.Rows);
    }

    /// <summary>Where a suggestion comes from: the kind of the source and its name ("Mod, test_2.pack"); null for a value or a bool.</summary>
    public static string? SuggestionSourceText(Suggestion suggestion, AppTexts texts)
    {
        ArgumentNullException.ThrowIfNull(suggestion);
        ArgumentNullException.ThrowIfNull(texts);
        if (suggestion.Source is not { } source)
        {
            return null;
        }

        var kind = SourceText(source, texts);
        return suggestion.SourceName is { } name ? texts.AssistValueSource(kind, MessageText.EscapeControlCharacters(name)) : kind;
    }

    /// <summary>The text of a kind of source.</summary>
    public static string SourceText(SourceKind kind, AppTexts texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        return kind switch
        {
            SourceKind.Vanilla => texts.AssistSourceVanilla,
            SourceKind.Mod => texts.AssistSourceMod,
            SourceKind.Project => texts.AssistSourceProject,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
    }
}
