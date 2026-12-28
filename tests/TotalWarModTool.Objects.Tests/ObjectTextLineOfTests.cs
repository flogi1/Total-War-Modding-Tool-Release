using static TotalWarModTool.Objects.Tests.BlockFixture;

namespace TotalWarModTool.Objects.Tests;

public class ObjectTextLineOfTests
{
    private static string LineText(BlockLine line) => string.Concat(line.Spans.Select(span => span.Text));

    private static CategoryDefinition Rules(params SectionRule[] rules) => new(Root, "cat", rules, []);

    private static SectionRule Hidden(string table) => new(table, null, null, SectionMode.List, null, true);

    [Fact]
    public void The_field_line_of_a_section_row_is_found()
    {
        // Units come first in the view but last in the block, so the index of the section differs from its place in the block.
        var view = View(RootRow(),
        [
            Section("units_tables", "building", true, UnitRow("u1")),
            Section("effects_tables", "building", false, EffectRow("e1")),
        ]);
        var category = Rules(
            new SectionRule("effects_tables", null, null, SectionMode.List, null, false),
            new SectionRule("units_tables", null, null, SectionMode.List, null, false));
        var block = ObjectText.RenderBlock(view, category);
        Assert.Equal(1, block.Sections[0].Section);

        var found = ObjectText.LineOf(view, block, Id("effects_tables", "e1"), "SCOPE");

        Assert.NotNull(found);
        Assert.Equal(1, found.Section);
        Assert.Equal(BlockLineKind.RowField, block.Lines[found.Line].Kind);
        Assert.StartsWith("scope", LineText(block.Lines[found.Line]), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("unit")]
    [InlineData("nope")]
    public void A_row_without_such_a_field_line_gives_its_head_line(string? field)
    {
        var unit = UnitRow("u1") with { RowId = Id("units_tables", "u1") };
        var view = View(RootRow(), [Section("units_tables", "building", true, unit)]);
        var block = ObjectText.RenderBlock(view, BlockFixture.Category);

        var found = ObjectText.LineOf(view, block, Id("units_tables", "u1"), field);

        Assert.Equal(new BlockRowLine(block.Sections[0].Rows[0].FirstLine, 0), found);
        Assert.Equal(BlockLineKind.RowHead, block.Lines[found!.Line].Kind);
    }

    [Fact]
    public void A_field_that_only_a_text_line_names_gives_the_head_line()
    {
        var view = Full();
        var block = ObjectText.RenderBlock(view, null);

        var found = ObjectText.LineOf(view, block, Id("effects_tables", "e1"), "description");

        Assert.NotNull(found);
        Assert.Equal(BlockLineKind.RowHead, block.Lines[found.Line].Kind);
    }

    [Fact]
    public void The_root_row_gives_its_field_line()
    {
        var view = Full();
        var block = ObjectText.RenderBlock(view, null);

        var found = ObjectText.LineOf(view, block, Id(Root, "b1"), "Create_Cost");

        Assert.NotNull(found);
        Assert.Null(found.Section);
        Assert.Equal(BlockLineKind.RootField, block.Lines[found.Line].Kind);
        Assert.StartsWith("create_cost", LineText(block.Lines[found.Line]), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("nope")]
    [InlineData("onscreen_name")]
    public void The_root_row_without_field_gives_the_first_line_after_the_head(string? field)
    {
        // A warning stands between the head and the root fields.
        var view = View(RootRow(),
            texts: Full().Texts,
            warnings: [new ObjectWarning(ObjectWarningKind.LoadOrder, null, "detail")]);
        var block = ObjectText.RenderBlock(view, null);

        var found = ObjectText.LineOf(view, block, Id(Root, "b1"), field);

        Assert.NotNull(found);
        Assert.Null(found.Section);
        Assert.Equal("level_name = b1", LineText(block.Lines[found.Line]));
        Assert.Equal(BlockLineKind.Annotation, block.Lines[found.Line - 1].Kind);
    }

    [Fact]
    public void The_root_row_of_a_block_without_field_lines_gives_line_zero()
    {
        var view = View(RootRow() with { Fields = [] });
        var block = ObjectText.RenderBlock(view, null);

        Assert.Equal(new BlockRowLine(0, null), ObjectText.LineOf(view, block, Id(Root, "b1"), "create_cost"));
    }

    [Fact]
    public void The_root_row_wins_over_a_section_row_with_the_same_id()
    {
        var view = View(RootRow(),
            [Section("effects_tables", "building", false, EffectRow("e1") with { RowId = Id(Root, "b1") })]);
        var block = ObjectText.RenderBlock(view, null);

        var found = ObjectText.LineOf(view, block, Id(Root, "b1"), null);

        Assert.Equal(new BlockRowLine(1, null), found);
    }

    [Fact]
    public void A_row_of_a_hidden_section_is_not_found()
    {
        var row = EffectRow("e1") with { RowId = Id("cai_x_tables", "k1") };
        var view = View(RootRow(), [Section("cai_x_tables", "building", false, row)]);
        Assert.NotNull(ObjectText.LineOf(view, ObjectText.RenderBlock(view, null), Id("cai_x_tables", "k1"), null));

        var found = ObjectText.LineOf(view, ObjectText.RenderBlock(view, BlockFixture.Category), Id("cai_x_tables", "k1"), null);

        Assert.Null(found);
    }

    [Fact]
    public void A_shown_row_is_found_behind_a_hidden_one_with_the_same_id()
    {
        var view = View(RootRow(),
        [
            Section("cai_x_tables", "building", false, EffectRow("e1")),
            Section("effects_tables", "building", false, EffectRow("e1")),
        ]);
        var block = ObjectText.RenderBlock(view, Rules(Hidden("cai_x_tables")));

        var found = ObjectText.LineOf(view, block, Id("effects_tables", "e1"), null);

        Assert.Equal(new BlockRowLine(block.Sections[0].Rows[0].FirstLine, 1), found);
    }

    [Fact]
    public void An_unknown_row_is_not_found()
    {
        var view = Full();
        var block = ObjectText.RenderBlock(view, null);

        Assert.Null(ObjectText.LineOf(view, block, Id("effects_tables", "E1"), "scope"));
        Assert.Null(ObjectText.LineOf(view, block, Id(Root, "b2"), null));
    }

    [Fact]
    public void A_row_without_key_is_never_matched()
    {
        var view = View(RootRow() with { RowId = null }, [Section("units_tables", "building", true, UnitRow("u1"))]);
        var block = ObjectText.RenderBlock(view, null);

        Assert.Null(ObjectText.LineOf(view, block, Id("units_tables", "u1"), "unit"));
        Assert.Null(ObjectText.LineOf(view, block, Id(Root, "b1"), null));
    }

    [Fact]
    public void The_first_of_two_rows_with_the_same_id_wins()
    {
        var view = View(RootRow(),
            [Section("effects_tables", "building", false, EffectRow("e1", scope: "first"), EffectRow("e1", scope: "second"))]);
        var block = ObjectText.RenderBlock(view, null);

        var found = ObjectText.LineOf(view, block, Id("effects_tables", "e1"), "scope");

        Assert.NotNull(found);
        Assert.Equal("scope = first", LineText(block.Lines[found.Line]));
    }

    [Fact]
    public void The_table_of_the_id_is_matched_ignoring_case()
    {
        var view = Full();
        var block = ObjectText.RenderBlock(view, null);

        var found = ObjectText.LineOf(view, block, Id("EFFECTS_Tables", "e1"), "scope");

        Assert.NotNull(found);
        Assert.Equal("scope = province", LineText(block.Lines[found.Line]));
    }
}
