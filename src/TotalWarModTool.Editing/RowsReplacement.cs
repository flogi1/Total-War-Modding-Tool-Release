namespace TotalWarModTool.Editing;

/// <summary>
/// New rows for one document, checked by <see cref="RowsDocument.CheckReplacement"/> (any thread) and used once by
/// <see cref="RowsDocument.ReplaceRows"/>.
/// </summary>
public sealed class RowsReplacement
{
    internal RowsReplacement(RowsDocument document, object?[][] rows)
    {
        Document = document;
        Rows = rows;
    }

    public int RowCount => Rows.Length;

    internal RowsDocument Document { get; }

    internal object?[][] Rows { get; }

    internal bool Used { get; set; }
}
