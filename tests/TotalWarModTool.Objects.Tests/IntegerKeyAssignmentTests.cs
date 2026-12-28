using TotalWarModTool.Schema;
using TotalWarModTool.Tables;
using static TotalWarModTool.Objects.Tests.TestSchema;

namespace TotalWarModTool.Objects.Tests;

public class IntegerKeyAssignmentTests
{
    private static readonly ReferenceGraph Graph = ReferenceGraph.Build(
        Build(
            ("things_tables", 1, [Field("id", FieldType.I32, key: true), Field("name")]),
            ("pairs_tables", 1, [Field("a", FieldType.I32, key: true), Field("b", FieldType.I64, key: true), Field("note")]),
            ("named_tables", 1, [Field("key", key: true), Field("amount", FieldType.I32)]),
            ("linked_tables", 1, [Field("target", FieldType.I32, key: true, reference: ("things", "id")), Field("note")])),
        GameTableVersions.Empty);

    private sealed class FakeKeys
    {
        private int _next = 1000;

        public List<(string Table, string Field)> Calls { get; } = [];

        public string Next(string table, string field)
        {
            Calls.Add((table, field));
            return (_next++).ToString();
        }
    }

    private static RowChange Row(RowChangeKind kind, string table, params string[] cells) =>
        new(kind, table, null, null, cells, [], null, 1, kind == RowChangeKind.Insert ? null : cells);

    private static ObjectChanges Changes(params RowChange[] rows) => new(rows, [], []);

    [Fact]
    public void An_empty_integer_key_of_an_insert_is_assigned()
    {
        var keys = new FakeKeys();
        var result = IntegerKeyAssignment.Assign(Changes(Row(RowChangeKind.Insert, "things_tables", "", "x")), Graph, keys.Next);

        Assert.Equal(["1000", "x"], result.Rows[0].Cells);
        Assert.Equal([("things_tables", "id")], keys.Calls);
    }

    [Fact]
    public void A_full_integer_key_stays()
    {
        var keys = new FakeKeys();
        var result = IntegerKeyAssignment.Assign(Changes(Row(RowChangeKind.Insert, "things_tables", "7", "x")), Graph, keys.Next);

        Assert.Equal(["7", "x"], result.Rows[0].Cells);
        Assert.Empty(keys.Calls);
    }

    [Fact]
    public void Set_and_delete_changes_are_untouched()
    {
        var keys = new FakeKeys();
        var input = Changes(Row(RowChangeKind.Set, "things_tables", "", "x"), Row(RowChangeKind.Delete, "things_tables", "", "y"));
        var result = IntegerKeyAssignment.Assign(input, Graph, keys.Next);

        Assert.Same(input, result);
        Assert.Empty(keys.Calls);
    }

    [Fact]
    public void Only_the_empty_field_of_a_composite_integer_key_is_assigned()
    {
        var keys = new FakeKeys();
        var result = IntegerKeyAssignment.Assign(Changes(Row(RowChangeKind.Insert, "pairs_tables", "5", "  ", "n")), Graph, keys.Next);

        Assert.Equal(["5", "1000", "n"], result.Rows[0].Cells);
        Assert.Equal([("pairs_tables", "b")], keys.Calls);
    }

    [Fact]
    public void A_string_key_is_never_assigned()
    {
        var keys = new FakeKeys();
        var input = Changes(Row(RowChangeKind.Insert, "named_tables", "", ""));
        var result = IntegerKeyAssignment.Assign(input, Graph, keys.Next);

        Assert.Same(input, result);
        Assert.Empty(keys.Calls);
    }

    [Fact]
    public void Changes_without_empty_keys_return_the_same_instance()
    {
        var keys = new FakeKeys();
        var input = Changes(Row(RowChangeKind.Insert, "things_tables", "3", "x"), Row(RowChangeKind.Insert, "unknown_tables", "", ""));
        var result = IntegerKeyAssignment.Assign(input, Graph, keys.Next);

        Assert.Same(input, result);
        Assert.Empty(keys.Calls);
    }

    [Fact]
    public void An_integer_key_that_references_another_table_is_never_assigned()
    {
        // A foreign key needs a row of the other table; a random value would point nowhere.
        var keys = new FakeKeys();
        var input = Changes(Row(RowChangeKind.Insert, "linked_tables", "", "n"));
        var result = IntegerKeyAssignment.Assign(input, Graph, keys.Next);

        Assert.Same(input, result);
        Assert.Empty(keys.Calls);
    }
}
