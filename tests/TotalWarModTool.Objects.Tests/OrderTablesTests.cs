using TotalWarModTool.PackFiles;
using TotalWarModTool.Schema;
using static TotalWarModTool.Objects.Tests.TestSchema;
using TotalWarModTool.Tables;

namespace TotalWarModTool.Objects.Tests;

public class OrderTablesTests
{
    private static readonly GameSchema Schema = Build(
        ("units_tables", 1, [Field("key", key: true), Field("name")]),
        ("buildings_tables", 1, [Field("key", key: true)]),
        ("pairs_tables", 1, [Field("a", key: true), Field("n", FieldType.I32, key: true)]),
        ("plain_tables", 1, [Field("x")]),
        ("allowed_tables", 1,
        [
            Field("key", key: true),
            Field("unit", reference: ("units", "key")),
            Field("building", reference: ("buildings", "key")),
        ]));

    private static readonly ReferenceGraph Graph = ReferenceGraph.Build(Schema, GameTableVersions.Empty);

    private static readonly CancellationToken None = CancellationToken.None;

    private static OrderTables New(LoadOrder order, TableStore? store = null) =>
        new(store ?? new TableStore(Schema, Graph), Graph, order, None);

    private static TableSource Vanilla(TempDir tmp) => TestSources.Vanilla(TestSources.WritePack(tmp.File("vanilla.pack"), Schema,
        ("units_tables", 1, [["u1", "Alpha"]]),
        ("buildings_tables", 1, [["b1"]])));

    /// <summary>A pack with one entry per table that cannot be decoded.</summary>
    private static TableSource Broken(TempDir tmp, string name, params string[] tables)
    {
        var builder = new PackBuilder();
        foreach (var table in tables)
        {
            builder.AddEntry($"db/{table}/{name}", [1, 2, 3]);
        }

        return TestSources.Mod(builder.WriteTo(tmp.File(name + ".pack")));
    }

    [Theory]
    [InlineData("u1", false, "units_tables", ReferenceAnswer.Found)]
    [InlineData("nope", false, "units_tables", ReferenceAnswer.Missing)]
    [InlineData("nope", true, "units_tables", ReferenceAnswer.MissingUncertain)]
    [InlineData("u1", true, "units_tables", ReferenceAnswer.Found)]
    [InlineData("u1", false, "pairs_tables", ReferenceAnswer.Unknown)]
    public void Find_answers(string value, bool broken, string table, ReferenceAnswer expected)
    {
        using var tmp = new TempDir();
        var order = broken
            ? TestSources.Order(Vanilla(tmp), Broken(tmp, "bad", "units_tables"))
            : TestSources.Order(Vanilla(tmp));

        var column = table == "pairs_tables" ? "a" : "key";
        Assert.Equal(expected, New(order).Find(table, column, value));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Find_is_unknown_when_the_target_lacks_the_column(bool broken)
    {
        using var tmp = new TempDir();
        var order = broken
            ? TestSources.Order(Vanilla(tmp), Broken(tmp, "bad", "units_tables"))
            : TestSources.Order(Vanilla(tmp));

        Assert.Equal(ReferenceAnswer.Unknown, New(order).Find("units_tables", "nope", "u1"));
    }

    [Fact]
    public void Table_is_fetched_once_per_run()
    {
        using var tmp = new TempDir();
        var order = TestSources.Order(Vanilla(tmp));
        var store = new TableStore(Schema, Graph, maxCacheBytes: 0);
        var tables = New(order, store);
        var first = tables.Table("units_tables");

        TestSources.WritePack(tmp.File("vanilla.pack"), Schema, ("units_tables", 1, [["u1", "Alpha"], ["u2", "Beta"]]));

        Assert.Same(first, tables.Table("UNITS_TABLES"));
        Assert.Equal(2, New(order, store).Table("units_tables").Rows.Count);
    }

    [Fact]
    public void ProblemsBehind_takes_only_uncertain_missing_references()
    {
        using var tmp = new TempDir();
        var tables = New(TestSources.Order(Vanilla(tmp), Broken(tmp, "bad", "units_tables", "buildings_tables", "plain_tables")));
        RowFinding[] findings =
        [
            new(RowFindingKind.ReferenceNotFound, "building", "x", "buildings_tables", "key", Certain: true),
            new(RowFindingKind.ReferenceNotFound, "unit", "x", "units_tables", "key", Certain: false),
            new(RowFindingKind.RequiredValueEmpty, "x", "", "plain_tables", null, Certain: false),
            new(RowFindingKind.ReferenceNotFound, "unit", "y", "units_tables", "key", Certain: false),
        ];

        var problem = Assert.Single(tables.ProblemsBehind(findings));

        Assert.Equal("db/units_tables/bad", problem.EntryPath);
    }

    [Fact]
    public void ObjectTargets_without_a_row_id_gives_only_referenced_rows()
    {
        using var tmp = new TempDir();
        var tables = New(TestSources.Order(Vanilla(tmp)));

        var targets = tables.ObjectTargets(null, Graph.Current("allowed_tables")!, ["a1", "u1", "b1"],
            ["allowed_tables", "buildings_tables"], max: 5);

        Assert.Equal([new ObjectId("buildings_tables", ["b1"]), new ObjectId("units_tables", ["u1"])], targets);
    }

    [Fact]
    public void KeyValuesOf_gives_the_formatted_key_cells()
    {
        using var tmp = new TempDir();
        var tables = New(TestSources.Order(TestSources.Vanilla(TestSources.WritePack(tmp.File("keys.pack"), Schema,
            ("pairs_tables", 1, [["a", 7]]),
            ("plain_tables", 1, [["x"]])))));
        var pairs = tables.Table("pairs_tables");
        var plain = tables.Table("plain_tables");

        Assert.Equal(["a", "7"], pairs.KeyValuesOf(pairs.Rows[0]));
        Assert.Empty(plain.KeyValuesOf(plain.Rows[0]));
    }

    [Theory]
    [InlineData("UNITS", "units_tables")]
    [InlineData("units_tables", "units_tables")]
    [InlineData("Units_Tables", "units_tables")]
    [InlineData("nope", "nope")]
    [InlineData("nope_tables", "nope_tables")]
    public void CanonicalTableName_gives_the_spelling_of_the_schema(string name, string expected) =>
        Assert.Equal(expected, Graph.CanonicalTableName(name));
}
