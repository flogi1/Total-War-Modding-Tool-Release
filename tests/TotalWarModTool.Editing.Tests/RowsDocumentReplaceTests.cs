using TotalWarModTool.Editing;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;

namespace TotalWarModTool.Editing.Tests;

// The step that replaces all rows, the snapshot, the state token and "never saved": what the backup of unsaved work needs.
public class RowsDocumentReplaceTests
{
    private static readonly TableDefinition Definition = new(1,
    [
        new FieldDefinition("name", FieldType.StringU8, nameof(FieldType.StringU8), true, null),
        new FieldDefinition("num", FieldType.I32, nameof(FieldType.I32), false, null),
    ]);

    private static object?[] TableRow(int seed) => ["name" + seed, seed];

    private static object?[] LocCells(int seed) => ["key" + seed, "text" + seed, false];

    private static RowsDocument NewDocument(DocumentKind kind, int rowCount)
    {
        if (kind == DocumentKind.Table)
        {
            var rows = Enumerable.Range(0, rowCount).Select(TableRow).ToList();
            return RowsDocument.ForTable("test_tables", 1, @"db\test_tables\data__", Definition, rows);
        }

        return RowsDocument.ForLoc(@"text\db\test__.loc", Enumerable.Range(0, rowCount).Select(i => new LocRow("key" + i, "text" + i, false)).ToList());
    }

    private static object?[][] NewRows(DocumentKind kind, int count) =>
        Enumerable.Range(100, count).Select(i => kind == DocumentKind.Table ? TableRow(i) : LocCells(i)).ToArray();

    private static List<DocumentChange> Record(RowsDocument document)
    {
        var changes = new List<DocumentChange>();
        document.Changed += (_, c) => changes.Add(c);
        return changes;
    }

    private static DocumentEdit Replace(RowsDocument document, params object?[][] rows) => document.ReplaceRows(document.CheckReplacement(rows));

    private static void AssertSameArrays(IReadOnlyList<object?[]> expected, RowsDocument document)
    {
        Assert.Equal(expected.Count, document.Rows.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Same(expected[i], document.Rows[i]);
        }
    }

    [Theory]
    [InlineData(DocumentKind.Table)]
    [InlineData(DocumentKind.Loc)]
    public void Replace_swaps_all_rows_in_one_change(DocumentKind kind)
    {
        var document = NewDocument(kind, 3);
        var changes = Record(document);
        var rows = NewRows(kind, 2);
        var checkedRows = document.CheckReplacement(rows);
        Assert.Equal(2, checkedRows.RowCount);

        var edit = document.ReplaceRows(checkedRows);
        Assert.Empty(changes);
        edit.Do();

        var change = Assert.Single(changes);
        Assert.Equal(DocumentChangeKind.RowsReplaced, change.Kind);
        Assert.Empty(change.RowIndexes);
        Assert.Equal(-1, change.Column);
        AssertSameArrays(rows, document);
        Assert.True(document.IsModified);
        Assert.Equal("restore rows " + document.PackPath, edit.Description);
    }

    [Theory]
    [InlineData(DocumentKind.Table)]
    [InlineData(DocumentKind.Loc)]
    public void Undo_brings_back_the_same_row_arrays(DocumentKind kind)
    {
        var document = NewDocument(kind, 3);
        var original = document.Rows.ToList();
        var edit = Replace(document, NewRows(kind, 2));

        edit.Do();
        edit.Undo();

        AssertSameArrays(original, document);
        Assert.False(document.IsModified);
    }

    [Theory]
    [InlineData(DocumentKind.Table)]
    [InlineData(DocumentKind.Loc)]
    public void Redo_brings_back_the_new_ones(DocumentKind kind)
    {
        var document = NewDocument(kind, 3);
        var rows = NewRows(kind, 2);
        var edit = Replace(document, rows);

        edit.Do();
        edit.Undo();
        edit.Do();

        AssertSameArrays(rows, document);
        Assert.True(document.IsModified);
    }

    [Theory]
    [InlineData(DocumentKind.Table)]
    [InlineData(DocumentKind.Loc)]
    public void A_step_made_before_the_replace_can_still_be_undone_after_it(DocumentKind kind)
    {
        var document = NewDocument(kind, 3);
        var old = document.Rows[1][0];
        var set = document.SetCell(1, 0, "changed");
        set.Do();
        var replace = Replace(document, NewRows(kind, 2));
        replace.Do();

        replace.Undo();
        set.Undo();

        Assert.Equal(old, document.Rows[1][0]);
    }

    [Theory]
    [InlineData(DocumentKind.Table)]
    [InlineData(DocumentKind.Loc)]
    public void Zero_rows_work_on_both_sides(DocumentKind kind)
    {
        var empty = NewDocument(kind, 0);
        var fill = Replace(empty, NewRows(kind, 2));
        fill.Do();
        Assert.Equal(2, empty.Rows.Count);
        fill.Undo();
        Assert.Empty(empty.Rows);

        var full = NewDocument(kind, 2);
        var original = full.Rows.ToList();
        var clear = Replace(full);
        clear.Do();
        Assert.Empty(full.Rows);
        Assert.True(full.IsModified);
        clear.Undo();
        AssertSameArrays(original, full);
    }

    [Fact]
    public void A_value_the_writer_refuses_is_refused()
    {
        var document = NewDocument(DocumentKind.Table, 2);

        Assert.Throws<ArgumentException>(() => document.CheckReplacement([TableRow(1), ["a", "not a number"]]));
        Assert.Equal(2, document.Rows.Count);
        Assert.False(document.IsModified);
    }

    [Fact]
    public void A_row_with_the_wrong_cell_count_is_refused()
    {
        var document = NewDocument(DocumentKind.Table, 2);
        var twice = TableRow(5);

        Assert.Throws<ArgumentException>(() => document.CheckReplacement([["only one"]]));
        Assert.Throws<ArgumentException>(() => document.CheckReplacement([twice, twice]));
        Assert.Equal(2, document.Rows.Count);
        Assert.False(document.IsModified);
    }

    [Fact]
    public void A_replacement_is_used_once_on_its_own_document_and_never_holds_a_row_of_it()
    {
        var document = NewDocument(DocumentKind.Table, 2);
        var other = NewDocument(DocumentKind.Table, 2);
        var replacement = document.CheckReplacement([TableRow(7)]);

        Assert.Throws<ArgumentException>(() => other.ReplaceRows(replacement));
        document.ReplaceRows(replacement);
        Assert.Throws<ArgumentException>(() => document.ReplaceRows(replacement));
        Assert.Throws<ArgumentException>(() => document.ReplaceRows(document.CheckReplacement([document.Rows[0]])));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_handler_that_throws_rolls_the_replace_back(bool onModified)
    {
        var document = NewDocument(DocumentKind.Table, 3);
        var original = document.Rows.ToList();
        var rows = NewRows(DocumentKind.Table, 2);
        var edit = Replace(document, rows);
        var failing = true;
        void Fail()
        {
            if (failing)
            {
                throw new InvalidTimeZoneException();
            }
        }

        if (onModified)
        {
            document.ModifiedChanged += (_, _) => Fail();
        }
        else
        {
            document.Changed += (_, _) => Fail();
        }

        Assert.Throws<InvalidTimeZoneException>(edit.Do);

        AssertSameArrays(original, document);
        Assert.False(document.IsModified);
        failing = false;
        edit.Do();
        AssertSameArrays(rows, document);
    }

    [Theory]
    [InlineData(DocumentKind.Table)]
    [InlineData(DocumentKind.Loc)]
    public void A_snapshot_does_not_see_later_edits(DocumentKind kind)
    {
        var document = NewDocument(kind, 2);
        var before = document.ToText();
        var snapshot = document.TakeSnapshot();

        document.SetCell(0, 0, "later").Do();

        Assert.Equal(before.Text, snapshot.ToText().Text);
        Assert.NotEqual(before.Text, document.ToText().Text);
    }

    [Fact]
    public void The_token_names_the_state()
    {
        var document = NewDocument(DocumentKind.Table, 2);
        var start = document.StateToken;
        var first = document.SetCell(0, 1, 50);
        Assert.Same(start, document.StateToken);

        first.Do();
        var afterFirst = document.StateToken;
        Assert.NotSame(start, afterFirst);
        first.Undo();
        Assert.Same(start, document.StateToken);
        first.Do();
        Assert.Same(afterFirst, document.StateToken);
        document.MarkSaved();
        Assert.Same(afterFirst, document.StateToken);

        document.SetCell(0, 1, 51).Do();
        Assert.NotSame(afterFirst, document.StateToken);
        Assert.NotSame(start, document.StateToken);
    }

    [Fact]
    public void A_document_that_was_never_saved_stays_modified()
    {
        var document = NewDocument(DocumentKind.Table, 2);
        var raised = 0;
        document.ModifiedChanged += (_, _) => raised++;

        document.MarkNeverSaved();
        Assert.True(document.IsModified);
        Assert.Equal(1, raised);

        var edit = document.SetCell(0, 1, 50);
        edit.Do();
        edit.Undo();
        Assert.True(document.IsModified);
        Assert.Equal(1, raised);

        document.MarkSaved();
        Assert.False(document.IsModified);
        Assert.Equal(2, raised);

        edit.Do();
        Assert.True(document.IsModified);
        edit.Undo();
        Assert.False(document.IsModified);
    }
}
