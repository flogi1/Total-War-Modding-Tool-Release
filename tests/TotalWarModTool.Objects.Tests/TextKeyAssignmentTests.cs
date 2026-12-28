using TotalWarModTool.Schema;
using TotalWarModTool.Tables;
using static TotalWarModTool.Objects.Tests.TestSchema;

namespace TotalWarModTool.Objects.Tests;

public class TextKeyAssignmentTests
{
    private const string Table = "levels_tables";

    private static readonly ReferenceGraph Graph = ReferenceGraph.Build(
        Build((Table, 1, [Field("level", key: true), Field("building"), Field("Short_Text"), Field("long_text")])),
        GameTableVersions.Empty);

    private static readonly string[] Sharing = ["short_text", "long_text"];

    private static RowChange Row(RowChangeKind kind = RowChangeKind.Insert) =>
        new(kind, Table, "building", "wh_boss", ["l1", "wh_boss", "", "keep"], kind == RowChangeKind.Set ? ["short_text"] : [], null, 4,
            kind == RowChangeKind.Set ? ["l1", "wh_boss", "old", "keep"] : null);

    private static TextKeyRequest Request(int rowIndex = 0, string wish = "wh_boss", string text = "T", int line = 7, string field = "short_text") =>
        new(rowIndex, field, "p_", Sharing, wish, text, line);

    private static ObjectChanges With(RowChange[] rows, params TextKeyRequest[] requests) =>
        new(rows, [], []) { TextKeyRequests = requests };

    private static bool Never(string table, string column, string value) => false;

    private static bool NoLoc(string key) => false;

    private static ReferenceExists Used(params (string Column, string Value)[] used) =>
        (table, column, value) => table == Table && used.Any(u => string.Equals(u.Column, column, StringComparison.Ordinal) && u.Value == value);

    [Fact]
    public void A_free_wish_is_taken()
    {
        var result = TextKeyAssignment.Assign(With([Row()], Request()), Graph, Never, NoLoc);

        Assert.Equal("wh_boss", result.Rows[0].Cells[2]);
        var text = Assert.Single(result.Texts);
        Assert.Equal(new TextChange(TextChangeKind.Insert, "p_wh_boss", "T", null, 7), text);
        Assert.Empty(result.TextKeyRequests);
        Assert.False(result.HasErrors);
        Assert.Equal(["l1", "wh_boss", "keep"], result.Rows[0].Cells.Where((_, i) => i != 2));
    }

    [Fact]
    public void A_set_row_keeps_its_changed_fields_and_gets_the_cell()
    {
        var result = TextKeyAssignment.Assign(With([Row(RowChangeKind.Set)], Request()), Graph, Never, NoLoc);

        Assert.Equal("wh_boss", result.Rows[0].Cells[2]);
        Assert.Equal(["short_text"], result.Rows[0].ChangedFields);
    }

    [Fact]
    public void A_wish_used_by_a_row_gets_suffix_2()
    {
        var result = TextKeyAssignment.Assign(With([Row()], Request()), Graph, Used(("short_text", "wh_boss")), NoLoc);

        Assert.Equal("wh_boss_2", result.Rows[0].Cells[2]);
        Assert.Equal("p_wh_boss_2", Assert.Single(result.Texts).Key);
    }

    [Fact]
    public void Wish_and_suffix_2_taken_gives_suffix_3()
    {
        var result = TextKeyAssignment.Assign(With([Row()], Request(wish: "wh_main_grn_boss")), Graph,
            Used(("short_text", "wh_main_grn_boss"), ("long_text", "wh_main_grn_boss_2")), NoLoc);

        Assert.Equal("wh_main_grn_boss_3", result.Rows[0].Cells[2]);
    }

    [Fact]
    public void A_wish_with_only_a_loc_entry_is_skipped()
    {
        var result = TextKeyAssignment.Assign(With([Row()], Request()), Graph, Never, key => key == "p_wh_boss");

        Assert.Equal("wh_boss_2", result.Rows[0].Cells[2]);
    }

    [Fact]
    public void Two_requests_with_the_same_wish_get_different_keys()
    {
        var rows = new[] { Row(), Row() };
        var result = TextKeyAssignment.Assign(With(rows, Request(0, text: "A", line: 7), Request(1, text: "B", line: 8)), Graph, Never, NoLoc);

        Assert.Equal("wh_boss", result.Rows[0].Cells[2]);
        Assert.Equal("wh_boss_2", result.Rows[1].Cells[2]);
        Assert.Equal(["p_wh_boss", "p_wh_boss_2"], result.Texts.Select(t => t.Key));
        Assert.Equal(["A", "B"], result.Texts.Select(t => t.Text));
    }

    [Fact]
    public void The_same_wish_under_another_prefix_is_not_taken()
    {
        var rows = new[] { Row(), Row() };
        var other = Request(1) with { Prefix = "q_", Field = "long_text" };
        var result = TextKeyAssignment.Assign(With(rows, Request(0), other), Graph, Never, NoLoc);

        Assert.Equal("wh_boss", result.Rows[0].Cells[2]);
        Assert.Equal("wh_boss", result.Rows[1].Cells[3]);
        Assert.Equal(["p_wh_boss", "q_wh_boss"], result.Texts.Select(t => t.Key));
    }

    [Fact]
    public void Any_sharing_field_blocks_a_candidate()
    {
        // The long text uses the wish; the request is for the short text field.
        var result = TextKeyAssignment.Assign(With([Row()], Request()), Graph, Used(("long_text", "wh_boss")), NoLoc);

        Assert.Equal("wh_boss_2", result.Rows[0].Cells[2]);
    }

    [Fact]
    public void No_free_key_is_NoFreeTextKey_and_nothing_assigned()
    {
        // Other requests are still assigned: only the request without a free candidate is left open.
        var rows = new[] { Row(), Row() };
        var blocked = Request(0, wish: "blocked", line: 9);
        var fine = Request(1, wish: "fine");
        ReferenceExists exists = (_, _, value) => value == "blocked" || value.StartsWith("blocked_", StringComparison.Ordinal);

        var result = TextKeyAssignment.Assign(With(rows, blocked, fine), Graph, exists, NoLoc);

        Assert.True(result.HasErrors);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(new BlockDiagnostic(9, DiagnosticSeverity.Error, DiagnosticKind.NoFreeTextKey, "blocked"), diagnostic);
        Assert.Equal("", result.Rows[0].Cells[2]);
        Assert.Equal("fine", result.Rows[1].Cells[2]);
        Assert.Equal("p_fine", Assert.Single(result.Texts).Key);
    }

    [Fact]
    public void Suffix_999_is_the_last_candidate()
    {
        var result = TextKeyAssignment.Assign(With([Row()], Request()), Graph,
            (_, _, value) => value != "wh_boss_999", NoLoc);

        Assert.Equal("wh_boss_999", result.Rows[0].Cells[2]);
    }

    [Fact]
    public void Without_requests_the_same_instance_returns()
    {
        var changes = new ObjectChanges([Row()], [], []);

        Assert.Same(changes, TextKeyAssignment.Assign(changes, Graph, Never, NoLoc));
    }
}
