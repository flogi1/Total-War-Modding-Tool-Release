using TotalWarModTool.Tables;

namespace TotalWarModTool.Editing;

/// <summary>A copy of the rows of a document. Any thread may turn it into text; later edits of the document do not reach it.</summary>
public sealed class RowsSnapshot
{
    private readonly Func<TsvWriteResult> _write;

    internal RowsSnapshot(Func<TsvWriteResult> write) => _write = write;

    /// <summary>As <see cref="RowsDocument.ToText"/> for the state the snapshot was taken in.</summary>
    public TsvWriteResult ToText() => _write();
}
