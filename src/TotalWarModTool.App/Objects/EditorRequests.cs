using TotalWarModTool.Catalog;
using TotalWarModTool.Objects;

namespace TotalWarModTool.App;

/// <summary>
/// Where the caret of an object editor stands. Line is the 1-based document line. Section is the section the line belongs to; null on the head,
/// the root fields, the blank lines outside a section and on lines no section can be found for. OnSectionHead: the line is the head of Section.
/// Value is the field whose value stands at the caret (<see cref="CaretValue"/>); null when there is none.
/// </summary>
public sealed record CaretPosition(int Line, SectionKey? Section, bool OnSectionHead, CaretValueField? Value = null);

/// <summary>A field whose value can be replaced: its canonical table, its index in the definition of the table and its name.</summary>
public sealed record CaretValueField(string Table, int FieldIndex, string FieldName);

/// <summary>A catalog candidate to insert: its key, the field of the section it goes into, and its rendered row.</summary>
public sealed record CandidateInsert(string Key, string FieldName, CandidateLines Lines);

/// <summary>What a tool asks the editor of an object tab to do; the editor owns the caret and the text, the tab only passes the request on.</summary>
public abstract record EditorRequest
{
    private EditorRequest()
    {
    }

    /// <summary>
    /// Catalog candidates for the caret (spec 5.7): the first fills the caret line when it has room for it (<see cref="CandidateFill"/>), the others
    /// (all of them when it has none) become new rows below the row block of the caret line, directly below it on a section head. The rendered
    /// lines carry no section indent; the editor adds the indent of a row line. The caret goes to the filled value or row, otherwise to the cursor
    /// place of the first new row.
    /// </summary>
    public sealed record InsertCandidates(IReadOnlyList<CandidateInsert> Candidates) : EditorRequest;

    /// <summary>
    /// The value at the caret becomes Text. Nothing happens when the value at the caret does not belong to Field (the caret moved on since it was
    /// reported).
    /// </summary>
    public sealed record ReplaceValue(CaretValueField Field, string Text) : EditorRequest;

    /// <summary>The caret goes to the block line with this index (index into BlockText.Lines) while it is intact, behind its indent.</summary>
    public sealed record JumpToBlockLine(int BlockLineIndex) : EditorRequest;

    /// <summary>A blank line, the section head and an empty row line at the end of the text; the caret goes to the end.</summary>
    public sealed record AppendSectionHead(string Head) : EditorRequest;
}
