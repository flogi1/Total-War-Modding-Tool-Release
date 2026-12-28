using TotalWarModTool.Objects;

namespace TotalWarModTool.App;

/// <summary>What a diagnostic of a block line says, the same in the tool tip and in the dialog of an apply.</summary>
internal static class DiagnosticMessage
{
    /// <summary>
    /// DiagnosticText(kind), plus " " and the escaped Detail for the kinds whose text relies on it: InvalidValue, ReferenceNotFound,
    /// RequiredValueEmpty, TextKeyWithoutText, NoFreeTextKey, ParentMissing and ParentNotInBlock.
    /// </summary>
    public static string Of(BlockDiagnostic diagnostic, AppTexts texts)
    {
        var text = texts.DiagnosticText(diagnostic.Kind);
        return diagnostic.Kind is DiagnosticKind.InvalidValue or DiagnosticKind.ReferenceNotFound or DiagnosticKind.RequiredValueEmpty
                or DiagnosticKind.TextKeyWithoutText or DiagnosticKind.NoFreeTextKey or DiagnosticKind.ParentMissing
                or DiagnosticKind.ParentNotInBlock && diagnostic.Detail.Length > 0
            ? text + " " + MessageText.EscapeControlCharacters(diagnostic.Detail)
            : text;
    }
}
