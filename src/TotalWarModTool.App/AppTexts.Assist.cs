namespace TotalWarModTool.App;

// Texts of the tool tips of the block editor over a field name and over a reference value.
public sealed partial class AppTexts
{
    /// <param name="name">The field name. Data, not a UI text.</param>
    /// <param name="type">The type of the field as the schema names it. Data, not a UI text.</param>
    public string AssistFieldHead(string name, string type) => F("assist.field.head", "{0} ({1})", name, type);

    public string AssistFieldKey => T("assist.field.key", "Key field");

    /// <param name="table">The short name of the referenced table. Data, not a UI text.</param>
    /// <param name="column">The referenced column. Data, not a UI text.</param>
    public string AssistFieldReference(string table, string column) => F("assist.field.reference", "Points to {0}.{1}", table, column);

    /// <param name="values">The sample values of the column, joined. Data, not a UI text.</param>
    public string AssistFieldValues(string values) => F("assist.field.values", "Values: {0}", values);

    public string AssistFieldUnverified => T("assist.field.unverified", "(unverified)");

    public string AssistFieldOpenKey => T("assist.field.openKey", "Leave empty: Apply assigns a key.");

    /// <param name="table">The short name of the target table. Data, not a UI text.</param>
    /// <param name="key">The value. Data, not a UI text.</param>
    public string AssistValueRow(string table, string key) => F("assist.value.row", "{0}: {1}", table, key);

    /// <param name="source">The kind of the source, see <see cref="AssistSourceVanilla"/>.</param>
    /// <param name="pack">The name of the pack or project. Data, not a UI text.</param>
    public string AssistValueSource(string source, string pack) => F("assist.value.source", "{0}, {1}", source, pack);

    public string AssistValueMissing => T("assist.value.missing", "No row with this value in the load order.");

    /// <summary>The spread of a number field over the rows of the candidate (spec Vorbelegen 5.5, 5.7).</summary>
    /// <param name="value">The most common value. Data, not a UI text.</param>
    /// <param name="min">The smallest value. Data, not a UI text.</param>
    /// <param name="max">The largest value. Data, not a UI text.</param>
    public string AssistTemplateNumber(string value, int count, int rows, string min, string max) =>
        F("assist.template.number", "Load order without your project: mostly {0} ({1} of {2} rows), range {3} to {4}", value, count, rows, min, max);

    /// <summary>The spread of a text field over the rows of the candidate.</summary>
    /// <param name="value">The most common value. Data, not a UI text.</param>
    public string AssistTemplateText(string value, int count, int rows) =>
        F("assist.template.text", "Load order without your project: mostly {0} ({1} of {2} rows)", value, count, rows);

    public string AssistSourceVanilla => T("assist.source.vanilla", "Vanilla");

    public string AssistSourceMod => T("assist.source.mod", "Mod");

    public string AssistSourceProject => T("assist.source.project", "Project");
}
