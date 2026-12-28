using TotalWarModTool.Objects;

namespace TotalWarModTool.App;

// Texts of a row finding, shared by the windows that show findings.
public sealed partial class AppTexts
{
    public string FindingField(string field, string value) => F("finding.field", "{0} = {1}", field, value);

    public string FindingUncertain(string sentence) => F("finding.uncertain", "uncertain: {0}", sentence);

    public string FindingReferenceNotFound(string table, string column) =>
        F("finding.referenceNotFound", "This value does not exist in {0}.{1}.", table, column);

    public string FindingRequiredValueEmpty => T("finding.requiredValueEmpty", "This field must not be empty.");

    public string FindingDuplicateKey => T("finding.duplicateKey", "The key occurs more than once in this source.");

    public string FindingOlderTableVersion => T("finding.olderTableVersion", "The file has an older table version than the game.");

    public string FindingUnchecked(int count) =>
        F("finding.unchecked", "References not checked: {0}. The target table is not in the schema, lacks the target column or has no data.",
            count);

    public string FindingProblems => T("finding.problems", "Sources that could not be read");

    public string FindingProblemEntry(string source, string entry) => F("finding.problem.entry", "{0}: {1}", source, entry);

    public string FindingShowInObject(string table, string key) => F("finding.showInObject", "Show in object: {0} {1}", table, key);

    public string FindingShowInTable => T("finding.showInTable", "Show in table");

    /// <summary>
    /// The sentence of one finding; empty for <see cref="RowFindingKind.ReferenceUnchecked"/>, which is counted instead. Table and column
    /// are those of a missing reference.
    /// </summary>
    public string FindingText(RowFindingKind kind, string table, string column) => kind switch
    {
        RowFindingKind.ReferenceNotFound => FindingReferenceNotFound(table, column),
        RowFindingKind.RequiredValueEmpty => FindingRequiredValueEmpty,
        RowFindingKind.DuplicateKey => FindingDuplicateKey,
        RowFindingKind.OlderTableVersion => FindingOlderTableVersion,
        _ => string.Empty,
    };
}
