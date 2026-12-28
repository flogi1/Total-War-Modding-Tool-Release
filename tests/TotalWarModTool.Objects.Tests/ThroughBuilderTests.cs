using TotalWarModTool.GameProfiles;
using TotalWarModTool.Operations;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;
using static TotalWarModTool.Objects.Tests.TestSchema;
using static TotalWarModTool.Objects.Tests.ThroughFixture;

namespace TotalWarModTool.Objects.Tests;

public class ThroughBuilderTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private sealed class FakeProgress : IProgress<OperationProgress>
    {
        public List<OperationProgress> Reports { get; } = [];

        public void Report(OperationProgress value) => Reports.Add(value);
    }

    private static (string Table, int Version, object?[][] Rows) T(string table, params object?[][] rows) => (table, 1, rows);

    private static object?[] R(params object?[] cells) => cells;

    /// <summary>t1 with the levels t1_1 and t1_2, t2 with t2_1, t3 with a level without effects, t4 without a level.</summary>
    private static (string Table, int Version, object?[][] Rows)[] Data() =>
    [
        T(Root, R("t1", "ic"), R("t2", "ic"), R("t3", "ic"), R("t4", "ic")),
        T(Levels, R("t1_1", "t1", 1), R("t1_2", "t1", 2), R("t2_1", "t2", 1), R("t3_1", "t3", 1)),
        T(Effects, R("t1_2", "e_b", "own", 8), R("t1_1", "e_a", "own", 8), R("t2_1", "e_a", "own", 8), R("t1_2", "e_a", "own", 8)),
    ];

    private static ObjectView Build(string trait, CategoryDefinition? category, GameSchema? schema = null,
        (string Table, int Version, object?[][] Rows)[]? tables = null, IProgress<OperationProgress>? progress = null)
    {
        schema ??= ThroughFixture.Schema;
        using var tmp = new TempDir();
        var pack = TestSources.Vanilla(TestSources.WritePack(tmp.File("vanilla.pack"), schema, tables ?? Data(), []));
        var graph = ReferenceGraph.Build(schema, GameTableVersions.Empty);
        var builder = new ObjectBuilder(graph, new TableStore(schema, graph), new LocStore());
        return builder.Build(new ObjectId(Root, [trait]), TestSources.OrderWithLoc(pack, pack), progress, None, category);
    }

    private static CategoryDefinition WithEffectRule(string field) => new(Root, "cat",
    [
        Category.Sections[0],
        new SectionRule(Effects, field, null, SectionMode.List, null, false) { Through = new ThroughRule(Levels, null) },
    ], []);

    private static (string, string) Keys(ObjectRow row) => (row.RowId!.KeyValues[0], row.RowId.KeyValues[1]);

    [Fact]
    public void The_effects_of_every_level_form_one_section()
    {
        var view = Build("t1", Category);

        var section = view.Sections[^1];
        Assert.Equal((Effects, "level"), (section.SourceTable, section.FieldName));
        Assert.Equal(new SectionParent(Levels, "trait"), section.Through);
        Assert.False(section.IsJunction);
        Assert.Equal([("t1_1", "e_a"), ("t1_2", "e_b"), ("t1_2", "e_a")], section.Rows.Select(Keys));
        Assert.All(section.Rows, row =>
        {
            Assert.Null(row.OtherEnd);
            Assert.Equal(ReferenceResolution.Unchecked, row.Fields.Single(f => f.Name == "effect").Resolution);
        });
        Assert.Null(view.Sections[0].Through);
        Assert.Empty(view.Warnings);
    }

    [Fact]
    public void A_level_key_that_occurs_twice_lists_its_effects_once()
    {
        var tables = Data();
        tables[1] = T(Levels, R("t1_1", "t1", 1), R("t1_1", "t1", 2));

        var view = Build("t1", Category, tables: tables);

        Assert.Equal([("t1_1", "e_a")], view.Sections[^1].Rows.Select(Keys));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void A_level_with_an_empty_key_pulls_in_no_effect(string key)
    {
        var tables = Data();
        tables[1] = T(Levels, R(key, "t1", 1), R("t1_2", "t1", 2));
        tables[2] = T(Effects, R(key, "e_a", "own", 8), R("t1_2", "e_a", "own", 8));

        var view = Build("t1", Category, tables: tables);

        Assert.Equal([("t1_2", "e_a")], view.Sections[^1].Rows.Select(Keys));
    }

    [Fact]
    public void The_unchanged_block_of_a_built_trait_gives_no_change()
    {
        var tables = Data();
        tables[1] = T(Levels, R("t1_1 ", "t1", 1), R("t1_2", "t1", 2));
        tables[2] = T(Effects, R("t1_1 ", "e_a", "own", 8), R("t1_2", "e_a", "", 0));
        var view = Build("t1", Category, tables: tables);

        var text = ObjectText.RenderBlock(view, Category).Text;
        var parsed = ObjectTextParser.Parse(text, view, Category, ThroughFixture.Graph);
        var changes = ObjectDiff.Compute(view, parsed, Category, ThroughFixture.Graph, null);

        Assert.Equal([("t1_1 ", "e_a"), ("t1_2", "e_a")], view.Sections[^1].Rows.Select(Keys));
        Assert.Empty(changes.Rows);
        Assert.True(changes.IsEmpty);
        Assert.Empty(changes.Diagnostics);
    }

    [Theory]
    [InlineData("t3")]
    [InlineData("t4")]
    public void Without_effects_there_is_no_section_but_the_table_is_watched(string trait)
    {
        var view = Build(trait, Category);

        Assert.DoesNotContain(view.Sections, s => s.SourceTable == Effects);
        Assert.Contains(Effects, view.Tables);
    }

    [Fact]
    public void Without_the_category_nothing_is_passed_through()
    {
        var view = Build("t1", null);

        Assert.DoesNotContain(view.Sections, s => s.SourceTable == Effects);
        Assert.DoesNotContain(Effects, view.Tables);
    }

    [Fact]
    public void A_rule_the_schema_does_not_confirm_changes_nothing()
    {
        var view = Build("t1", WithEffectRule("no_such_field"));
        var without = Build("t1", new CategoryDefinition(Root, "cat", [Category.Sections[0]], []));

        Assert.Equal(without.Sections.Select(s => (s.SourceTable, s.FieldName, s.Rows.Count)),
            view.Sections.Select(s => (s.SourceTable, s.FieldName, s.Rows.Count)));
        Assert.Equal(without.Tables, view.Tables);
        Assert.Empty(view.Warnings);
    }

    [Fact]
    public void A_junction_shaped_table_is_not_shown_as_a_junction()
    {
        var schema = TestSchema.Build(
            (Root, 1, [Field("key", key: true), Field("icon")]),
            (Levels, 1, [Field("key", key: true), Field("trait", reference: ("traits", "key")), Field("rank", FieldType.I32)]),
            (Effects, 1, [Field("level", key: true, reference: ("trait_levels", "key")), Field("effect", key: true, reference: ("effects", "effect"))]),
            ("effects_tables", 1, [Field("effect", key: true)]));
        Assert.True(ReferenceGraph.Build(schema, GameTableVersions.Empty).IsJunction(Effects));

        var view = Build("t1", Category, schema,
            [T(Root, R("t1", "ic")), T(Levels, R("t1_1", "t1", 1)), T(Effects, R("t1_1", "e_a"))]);

        var section = view.Sections[^1];
        Assert.Equal(Effects, section.SourceTable);
        Assert.False(section.IsJunction);
        Assert.Null(Assert.Single(section.Rows).OtherEnd);
    }

    [Fact]
    public void Progress_counts_the_passed_through_table()
    {
        var plain = new FakeProgress();
        var through = new FakeProgress();

        Build("t1", null, progress: plain);
        Build("t1", Category, progress: through);

        var last = through.Reports[^1];
        Assert.Equal(plain.Reports[^1].Total + 1, last.Total);
        Assert.Equal(last.Total, last.Done);
        Assert.Equal(Effects, last.Item);
    }
}
