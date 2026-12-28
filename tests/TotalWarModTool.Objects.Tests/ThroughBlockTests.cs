using static TotalWarModTool.Objects.Tests.BlockFixture;
using static TotalWarModTool.Objects.Tests.ThroughFixture;

namespace TotalWarModTool.Objects.Tests;

public class ThroughBlockTests
{
    private static BlockText Render() =>
        ObjectText.RenderBlock(ThroughFixture.View(["t1_1", "t1_2"], ("t1_1", "e_a"), ("t1_2", "e_a")), ThroughFixture.Category);

    // The value span of the first line that assigns the field in the section with the given index.
    private static TextSpan ValueOf(BlockText block, int section, string field) =>
        block.Lines.First(line => line.Section == section && line.Spans.Count > 2 && line.Spans[0].Text == field).Spans[2];

    [Fact]
    public void The_row_head_of_a_passed_through_section_names_the_parent()
    {
        Assert.Equal(Lines(
            "traits t1",
            "  key = t1",
            "  icon = ic",
            "",
            "trait_levels",
            "  key = t1_1",
            "    rank = 1",
            "",
            "  key = t1_2",
            "    rank = 1",
            "",
            "level_effects",
            "  level = t1_1  effect = e_a",
            "    scope = own",
            "    value = 8",
            "",
            "  level = t1_2  effect = e_a",
            "    scope = own",
            "    value = 8"), Render().Text);
    }

    [Fact]
    public void The_parent_value_is_a_link_to_the_level()
    {
        var level = ValueOf(Render(), 1, "level");

        Assert.Equal((SpanKind.Link, Id(Levels, "t1_1")), (level.Kind, level.Target));
    }

    [Fact]
    public void The_own_key_of_a_list_row_links_to_the_row()
    {
        var key = ValueOf(Render(), 0, "key");

        Assert.Equal(("t1_1", SpanKind.Link, Id(Levels, "t1_1")), (key.Text, key.Kind, key.Target));
    }
}
