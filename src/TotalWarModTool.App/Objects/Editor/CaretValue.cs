using TotalWarModTool.Catalog;
using TotalWarModTool.Objects;

namespace TotalWarModTool.App;

/// <summary>
/// The field whose value stands under the caret, read once for the suggestion window and for the caret the editor reports to the tools. Pure:
/// it reads the text and the graph, no table.
/// </summary>
internal static class CaretValue
{
    /// <summary>
    /// The value field under the column: the field of <see cref="TypedAt"/> when it is a value and takes a value alone. Null for a new row and for
    /// the candidate value on a row head without field lines: both take a whole row (<see cref="CandidateFill.IsRowHeadWithoutFieldLines"/>).
    /// </summary>
    /// <param name="lineText">The text of the caret line as it stands in the editor.</param>
    /// <param name="column">0-based caret column in <paramref name="lineText"/>.</param>
    /// <param name="caret">The caret line and the section it belongs to (<see cref="CaretSection"/>).</param>
    /// <param name="lineAt">The text of a 1-based document line; null behind the last line.</param>
    public static CaretField? At(string lineText, int column, CaretPosition caret, Func<int, string?> lineAt, ObjectView view,
        CategoryDefinition? category, ReferenceGraph graph)
    {
        if (TypedAt(lineText, column, caret, lineAt, view, category, graph) is not { Kind: CaretFieldKind.Value } field)
        {
            return null;
        }

        return field.Section is { } section
            && CandidateFill.IsRowHeadWithoutFieldLines(lineText, lineAt, caret.Line, field, ObjectText.RuleFor(category, section.Table, section.FieldName))
            ? null
            : field;
    }

    /// <summary>
    /// What can be typed at the column: a value or a new row outside a row block (<see cref="CandidateFill.OutsideRowBlock"/>), with the column
    /// not in front of it; null on a field name and everywhere else. Parameters as in <see cref="At"/>.
    /// </summary>
    public static CaretField? TypedAt(string lineText, int column, CaretPosition caret, Func<int, string?> lineAt, ObjectView view,
        CategoryDefinition? category, ReferenceGraph graph)
    {
        ArgumentNullException.ThrowIfNull(caret);
        var field = CandidateFill.OutsideRowBlock(CaretFieldResolver.Resolve(lineText, column, caret, view, category, graph), lineText, lineAt,
            caret.Line, category);
        return field is { Kind: not CaretFieldKind.Name } && column >= field.Start ? field : null;
    }
}
