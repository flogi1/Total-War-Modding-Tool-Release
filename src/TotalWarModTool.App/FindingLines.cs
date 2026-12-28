using TotalWarModTool.Objects;

namespace TotalWarModTool.App;

/// <summary>One finding: the field with its value (empty for a finding about the whole row) and what is wrong with it.</summary>
public sealed record FindingLine(string Field, string Sentence, bool Uncertain);

/// <summary>
/// The wording of findings, shared by the windows that show them. Values from tables, packs and projects are data and shown with control
/// characters escaped.
/// </summary>
internal static class FindingLines
{
    public static FindingLine Of(RowFinding finding, AppTexts texts)
    {
        var field = finding.Field is null ? string.Empty : texts.FindingField(Safe(finding.Field), Safe(finding.Value));
        var sentence = texts.FindingText(finding.Kind, ShortTable(finding.TargetTable), Safe(finding.TargetColumn));
        return new FindingLine(field, finding.Certain ? sentence : texts.FindingUncertain(sentence), !finding.Certain);
    }

    /// <summary>The source, with the file when the problem is about one.</summary>
    public static string ProblemText(SourceProblem problem, AppTexts texts) => problem.EntryPath.Length == 0
        ? Safe(problem.Source.Name)
        : texts.FindingProblemEntry(Safe(problem.Source.Name), Safe(problem.EntryPath));

    public static string TargetLabel(ObjectId target, AppTexts texts) =>
        texts.FindingShowInObject(ShortTable(target.Table), Safe(target.DisplayKey));

    /// <summary>Why a jump did not get there; empty for <see cref="JumpOutcome.None"/>.</summary>
    public static string JumpText(JumpOutcome outcome, AppTexts texts) => outcome switch
    {
        JumpOutcome.SourceGone => texts.ObjectsNoticeRowSourceGone,
        JumpOutcome.RowNotFound => texts.ObjectsNoticeRowNotFound,
        JumpOutcome.Busy => texts.ProjectBusy,
        _ => string.Empty,
    };

    public static string Safe(string? value) => MessageText.EscapeControlCharacters(value ?? string.Empty);

    public static string ShortTable(string? table) => Safe(table is null ? null : ObjectText.ShortTableName(table));
}
