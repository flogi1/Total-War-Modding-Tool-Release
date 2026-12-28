using static TotalWarModTool.Objects.Tests.ThroughFixture;

namespace TotalWarModTool.Objects.Tests;

public class ThroughTargetTests
{
    private static readonly ThroughSection Through = new(Category.Sections[1], Effects, "level", Levels, "trait");

    private static ObjectView Start() => ThroughFixture.View(["t1_1", "t1_2"], ("t1_1", "e_a"), ("t1_2", "e_a"), ("t1_2", "e_b"));

    private static string Render(ObjectView view) => ObjectText.RenderBlock(view, Category).Text;

    private static ParsedObject Parse(string text, ObjectView view) => ObjectTextParser.Parse(text, view, Category, Graph);

    private static IReadOnlyList<string> Keys(ParsedObject parsed) => ThroughTarget.ParentKeys(parsed, Graph, Levels, "trait");

    private static string? At(ParsedObject parsed, int line) => ThroughTarget.ParentAt(parsed, Through, Graph, line);

    private static IEnumerable<string> Present(ObjectView view, ParsedObject parsed, string parent) =>
        ThroughTarget.PresentAt(view, parsed, Through, "effect", parent).Order(StringComparer.Ordinal);

    /// <summary>The 1-based number of the first line that reads exactly as given.</summary>
    private static int LineOf(string text, string line) => text.Split('\n').ToList().IndexOf(line) is var index and >= 0
        ? index + 1
        : throw new InvalidOperationException("no line '" + line + "'");

    private static string Edit(string text, Action<List<string>> edit)
    {
        var lines = text.Split('\n').ToList();
        edit(lines);
        return string.Join('\n', lines);
    }

    [Fact]
    public void Parent_keys_come_in_text_order()
    {
        var view = Start();
        var text = Render(view);
        var first = LineOf(text, "  key = t1_1") - 1;
        var swapped = Edit(text, lines =>
        {
            var row = lines.GetRange(first, 2);
            lines.RemoveRange(first, 2);
            lines.InsertRange(first + 2, row);
        });
        var head = LineOf(text, "trait_levels") - 1;
        var levelsLast = Edit(text, lines =>
        {
            var section = lines.GetRange(head, 5);
            lines.RemoveRange(head, 6);
            lines.Add(string.Empty);
            lines.AddRange(section);
        });

        Assert.Equal(["t1_1", "t1_2"], Keys(Parse(text, view)));
        Assert.Equal(["t1_2", "t1_1"], Keys(Parse(swapped, view)));
        Assert.True(LineOf(levelsLast, "trait_levels") > LineOf(levelsLast, "level_effects"));
        Assert.Equal(["t1_1", "t1_2"], Keys(Parse(levelsLast, view)));
    }

    [Fact]
    public void Parent_keys_take_the_parent_table_without_its_suffix()
    {
        var view = Start();
        var parsed = Parse(Render(view), view);

        Assert.Equal(["t1_1", "t1_2"], ThroughTarget.ParentKeys(parsed, Graph, ObjectText.ShortTableName(Levels), "trait"));
    }

    [Fact]
    public void Parent_keys_leave_out_empty_and_repeated_keys()
    {
        var view = Start();
        var text = Edit(Render(view), lines =>
            lines.InsertRange(lines.IndexOf("  key = t1_2"), ["  key = ", "    rank = 1", "  key = t1_1", "    rank = 1"]));

        Assert.Equal(["t1_1", "t1_2"], Keys(Parse(text, view)));
    }

    [Theory]
    [InlineData("  level = t1_2  effect = e_a", 0, "t1_2")]
    [InlineData("  level = t1_2  effect = e_a", 1, "t1_2")]
    [InlineData("  level = t1_1  effect = e_a", 0, "t1_1")]
    public void The_target_is_the_parent_of_the_row_at_the_caret(string row, int below, string expected)
    {
        var view = Start();
        var text = Render(view);

        Assert.Equal(expected, At(Parse(text, view), LineOf(text, row) + below));
    }

    [Fact]
    public void A_blank_line_below_a_row_takes_the_parent_of_that_row()
    {
        var view = Start();
        var rendered = Render(view);
        var next = LineOf(rendered, "  level = t1_2  effect = e_a");
        var text = Edit(rendered, lines => lines.Insert(next - 1, string.Empty));

        Assert.Equal("t1_1", At(Parse(text, view), next));
    }

    [Fact]
    public void The_section_head_takes_the_first_parent()
    {
        var view = Start();
        var text = Render(view);

        Assert.Equal("t1_1", At(Parse(text, view), LineOf(text, "level_effects")));
    }

    [Fact]
    public void A_row_with_an_unknown_parent_keeps_what_it_names()
    {
        var view = Start();
        var text = Render(view).Replace("level = t1_2", "level = alt_2", StringComparison.Ordinal);

        Assert.Equal("alt_2", At(Parse(text, view), LineOf(text, "  level = alt_2  effect = e_b")));
    }

    [Fact]
    public void A_row_with_an_unknown_parent_decides_for_the_lines_below_it()
    {
        var view = Start();
        // Only the last row is renamed; the row above it still names the second parent and must not decide.
        var text = Render(view).Replace("level = t1_2  effect = e_b", "level = alt_2  effect = e_b", StringComparison.Ordinal) + "\n  ";

        var parsed = Parse(text, view);
        Assert.Equal("alt_2", At(parsed, LineOf(text, "  level = alt_2  effect = e_b")));
        Assert.Equal("alt_2", At(parsed, text.Split('\n').Length));
    }

    [Fact]
    public void An_unknown_parent_has_no_present_keys_but_its_own_rows()
    {
        var view = Start();
        var text = Render(view).Replace("level = t1_2  effect = e_b", "level = alt_2  effect = e_b", StringComparison.Ordinal);

        Assert.Equal(["e_b"], Present(view, Parse(text, view), "alt_2"));
    }

    [Fact]
    public void An_unknown_parent_without_any_parent_row_still_gives_no_target()
    {
        var view = ThroughFixture.View([]);
        var text = Render(view) + "\n\nlevel_effects\n  level = alt_2  effect = e_b";

        Assert.Null(At(Parse(text, view), text.Split('\n').Length));
    }

    [Fact]
    public void A_row_without_the_parent_field_takes_the_parent_of_the_row_above()
    {
        var view = Start();
        var text = Render(view).Replace("level = t1_2  effect = e_b", "effect = e_b", StringComparison.Ordinal);
        // As the very first row there is no row above that names one.
        var first = Edit(Render(view), lines => lines.Insert(lines.IndexOf("level_effects") + 1, "  effect = e_c"));

        Assert.Equal("t1_2", At(Parse(text, view), LineOf(text, "  effect = e_b")));
        Assert.Equal("t1_1", At(Parse(first, view), LineOf(first, "  effect = e_c")));
    }

    [Fact]
    public void A_row_with_an_empty_parent_value_takes_the_parent_of_the_row_above()
    {
        var view = Start();
        var text = Render(view).Replace("level = t1_2  effect = e_b", "level =   effect = e_b", StringComparison.Ordinal);

        Assert.Equal("t1_2", At(Parse(text, view), LineOf(text, "  level =   effect = e_b")));
    }

    [Fact]
    public void Text_typed_on_a_new_line_takes_the_parent_of_the_row_above()
    {
        var view = Start();
        var text = Render(view).TrimEnd('\n') + "\n  e_n";

        Assert.Equal("t1_2", At(Parse(text, view), LineOf(text, "  e_n")));
    }

    [Fact]
    public void A_head_without_rows_takes_the_first_parent()
    {
        var view = ThroughFixture.View(["t1_1", "t1_2"]);
        var text = Render(view) + "\n\nlevel_effects\n  ";

        Assert.Equal("t1_1", At(Parse(text, view), text.Split('\n').Length));
    }

    [Fact]
    public void Without_a_parent_row_there_is_no_target()
    {
        var view = ThroughFixture.View([]);
        var text = Render(view) + "\n\nlevel_effects\n  ";

        Assert.Null(At(Parse(text, view), text.Split('\n').Length));
    }

    [Fact]
    public void A_broken_line_elsewhere_changes_nothing()
    {
        var view = Start();
        var text = Edit(Render(view), lines =>
        {
            lines.Insert(lines.IndexOf("  key = t1_2"), "  ???");
            lines.AddRange([string.Empty, "nonsense_table"]);
        });
        var parsed = Parse(text, view);

        Assert.True(parsed.HasErrors);
        Assert.Equal(["t1_1", "t1_2"], Keys(parsed));
        Assert.Equal("t1_2", At(parsed, LineOf(text, "  level = t1_2  effect = e_b")));
        Assert.Equal(["e_a", "e_b"], Present(view, parsed, "t1_2"));
    }

    [Fact]
    public void Present_is_counted_per_parent()
    {
        var view = Start();
        var parsed = Parse(Render(view), view);

        Assert.Equal(["e_a"], Present(view, parsed, "t1_1"));
        Assert.Equal(["e_a", "e_b"], Present(view, parsed, "t1_2"));
    }

    [Fact]
    public void A_typed_row_counts_as_present()
    {
        var view = Start();
        var text = Render(view) + "\n  level = t1_1  effect = e_c";

        Assert.Equal(["e_a", "e_c"], Present(view, Parse(text, view), "t1_1"));
    }

    [Fact]
    public void A_row_removed_from_the_text_still_counts_while_the_view_holds_it()
    {
        var view = Start();
        var rendered = Render(view);
        var first = LineOf(rendered, "  level = t1_1  effect = e_a") - 1;
        var parsed = Parse(Edit(rendered, lines => lines.RemoveRange(first, 3)), view);

        Assert.DoesNotContain(parsed.Sections.Single(s => s.Through is not null).Rows, r => r.Fields.Any(f => f.Text == "t1_1"));
        Assert.Equal(["e_a"], Present(view, parsed, "t1_1"));
    }

    [Fact]
    public void Present_ignores_trailing_whitespace_on_the_parent()
    {
        var view = ThroughFixture.View(["t1_1 "], ("t1_1 ", "e_a"));
        // The text holds no effect row, so only the view can give the value.
        var parsed = Parse(Render(ThroughFixture.View(["t1_1"])), view);

        Assert.Equal(["e_a"], Present(view, parsed, "t1_1"));
        Assert.Equal(["e_a"], Present(view, parsed, "t1_1 "));
    }
}
