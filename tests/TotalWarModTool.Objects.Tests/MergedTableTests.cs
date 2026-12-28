using TotalWarModTool.Schema;
using static TotalWarModTool.Objects.Tests.TestSchema;
using TotalWarModTool.Tables;

namespace TotalWarModTool.Objects.Tests;

public class MergedTableTests
{
    private static readonly GameSchema Schema = Build(
        ("items_tables", 1, [Field("key", key: true), Field("group"), Field("n", FieldType.I32)]));

    private static MergedTable BuildTable(TempDir tmp, params object?[][] rows)
    {
        var source = TestSources.Vanilla(TestSources.WritePack(tmp.File("vanilla.pack"), Schema, ("items_tables", 1, rows)));
        var store = new TableStore(Schema, ReferenceGraph.Build(Schema, GameTableVersions.Empty), TableStore.DefaultMaxCacheBytes);
        return store.Get("items_tables", TestSources.Order(source), CancellationToken.None);
    }

    [Fact]
    public void Find_by_field_index_matches_find_by_name()
    {
        using var tmp = new TempDir();
        var table = BuildTable(tmp, ["a", "red", 1], ["b", "blue", 2], ["c", "red", 3]);

        var byName = table.FindByField("group", "red");
        var byIndex = table.FindByField(table.FieldIndex("group"), "red");

        Assert.Equal(["a", "c"], byIndex.Select(r => (string)r.Cells[0]!));
        Assert.Equal(byName.Count, byIndex.Count);
        for (var i = 0; i < byName.Count; i++)
        {
            Assert.Same(byName[i], byIndex[i]);
        }

        Assert.Same(table.Rows[0], byIndex[0]);
        Assert.Same(table.Rows[2], byIndex[1]);
        Assert.Empty(table.FindByField("group", "green"));
        Assert.Empty(table.FindByField("nope", "red"));
    }

    [Fact]
    public void Find_by_field_returns_the_same_rows_before_and_after_the_index_is_built()
    {
        using var tmp = new TempDir();
        var table = BuildTable(tmp, ["a", "red", 1], ["b", "blue", 2], ["c", "red", 3]);

        var first = table.FindByField(1, "red");
        var second = table.FindByField(1, "red");

        Assert.Equal(first.Count, second.Count);
        for (var i = 0; i < first.Count; i++)
        {
            Assert.Same(first[i], second[i]);
        }

        // The caller gets a copy: changing it must not change later results.
        ((List<MergedRow>)first).Clear();
        Assert.Equal(2, table.FindByField(1, "red").Count);
    }

    [Fact]
    public void Find_by_unknown_field_index_is_empty()
    {
        using var tmp = new TempDir();
        var table = BuildTable(tmp, ["a", "red", 1]);

        Assert.Empty(table.FindByField(-1, "red"));
        Assert.Empty(table.FindByField(table.Definition!.Fields.Count, "red"));
    }

    [Fact]
    public void Find_by_field_formats_integers_like_cell_text()
    {
        using var tmp = new TempDir();
        var table = BuildTable(tmp, ["a", "red", 4], ["b", "blue", 5], ["c", "red", 6]);

        var found = Assert.Single(table.FindByField(2, "5"));

        Assert.Equal("b", found.Cells[0]);
        Assert.Same(found, Assert.Single(table.FindByField("n", "5")));
    }
}
