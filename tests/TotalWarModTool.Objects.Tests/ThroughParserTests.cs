using static TotalWarModTool.Objects.Tests.BlockFixture;
using static TotalWarModTool.Objects.Tests.ThroughFixture;

namespace TotalWarModTool.Objects.Tests;

public class ThroughParserTests
{
    private static ParsedObject Parse(string text, ObjectView? baseline = null) =>
        ObjectTextParser.Parse(text, baseline ?? ThroughFixture.View(["t1_1"]), ThroughFixture.Category, ThroughFixture.Graph);

    /// <summary>The root with all its fields, then the given lines.</summary>
    private static string WithRoot(params string[] lines) => Lines(["traits t1", "  key = t1", "  icon = ic", .. lines]);

    private static (string Name, string Text)[] Fields(ParsedRow row) => row.Fields.Select(f => (f.Name, f.Text)).ToArray();

    [Fact]
    public void The_rendered_block_parses_without_diagnostics()
    {
        var view = ThroughFixture.View(["t1_1", "t1_2"], ("t1_1", "e_a"), ("t1_2", "e_a"));

        var parsed = Parse(ObjectText.RenderBlock(view, ThroughFixture.Category).Text, view);

        Assert.Empty(parsed.Diagnostics);
        var effects = Assert.Single(parsed.Sections, s => s.SourceTable == Effects);
        Assert.Equal(new SectionParent(Levels, "trait"), effects.Through);
        Assert.Equal("level", effects.FieldName);
        Assert.Equal(2, effects.Rows.Count);
        Assert.Equal([("level", "t1_1"), ("effect", "e_a"), ("scope", "own"), ("value", "8")], Fields(effects.Rows[0]));
        Assert.Null(Assert.Single(parsed.Sections, s => s.SourceTable == Levels).Through);
    }

    [Fact]
    public void The_head_is_read_when_the_view_has_no_such_section()
    {
        var parsed = Parse(WithRoot("level_effects", "  level = t1_1  effect = e_a"));

        Assert.Empty(parsed.Diagnostics);
        var effects = Assert.Single(parsed.Sections);
        Assert.Equal(Effects, effects.SourceTable);
        Assert.Single(effects.Rows);
    }

    [Fact]
    public void A_head_without_rows_is_neutral()
    {
        var parsed = Parse(WithRoot("level_effects"));

        Assert.Empty(parsed.Diagnostics);
        Assert.Empty(Assert.Single(parsed.Sections).Rows);
    }

    [Fact]
    public void The_head_may_name_the_field()
    {
        var named = Parse(WithRoot("level_effects.level", "  level = t1_1  effect = e_a"));

        Assert.Empty(named.Diagnostics);
        Assert.Equal("level", Assert.Single(named.Sections).FieldName);

        var other = Parse(WithRoot("level_effects.effect", "  level = t1_1  effect = e_a"));

        var diagnostic = Assert.Single(other.Diagnostics);
        Assert.Equal((DiagnosticKind.UnknownSection, 4), (diagnostic.Kind, diagnostic.Line));
        Assert.Empty(other.Sections);
    }

    [Fact]
    public void Without_the_rule_the_head_stays_unknown()
    {
        var text = WithRoot("level_effects", "  level = t1_1  effect = e_a", "    nonsense = 1");

        var parsed = ObjectTextParser.Parse(text, ThroughFixture.View(["t1_1"]), null, ThroughFixture.Graph);

        var diagnostic = Assert.Single(parsed.Diagnostics);
        Assert.Equal((DiagnosticKind.UnknownSection, 4), (diagnostic.Kind, diagnostic.Line));
        Assert.Empty(parsed.Sections);
    }

    [Fact]
    public void The_parent_field_may_stand_on_a_field_line()
    {
        var parsed = Parse(WithRoot("level_effects", "  effect = e_a", "    level = t1_1"));

        Assert.Empty(parsed.Diagnostics);
        Assert.Equal([("effect", "e_a"), ("level", "t1_1")], Fields(Assert.Single(Assert.Single(parsed.Sections).Rows)));
    }

    [Fact]
    public void The_section_repeated_is_reported()
    {
        var parsed = Parse(WithRoot("level_effects", "level_effects"));

        var diagnostic = Assert.Single(parsed.Diagnostics);
        Assert.Equal((DiagnosticKind.UnknownSection, 5, "section repeated"), (diagnostic.Kind, diagnostic.Line, diagnostic.Detail));
    }

    [Fact]
    public void A_hidden_passed_through_section_is_reported()
    {
        var category = ThroughFixture.Category with
        {
            Sections = ThroughFixture.Category.Sections.Select(rule => rule.Table == Effects ? rule with { Hidden = true } : rule).ToList(),
        };

        var parsed = ObjectTextParser.Parse(WithRoot("level_effects"), ThroughFixture.View(["t1_1"]), category, ThroughFixture.Graph);

        Assert.Equal(DiagnosticKind.HiddenSection, Assert.Single(parsed.Diagnostics).Kind);
    }
}
