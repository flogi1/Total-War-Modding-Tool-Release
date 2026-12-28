using TotalWarModTool.Objects;

namespace TotalWarModTool.App.Tests;

public class InsertTextTests
{
    [Fact] public void Row_indents_every_line_and_puts_the_cursor_behind_the_indent_of_its_line()
    {
        var (text, offset) = InsertText.Row(new CandidateLines(["effect = 3", "  scope = "], 1, 10), 2);

        Assert.Equal("  effect = 3\n    scope = ", text);
        Assert.Equal(text.Length, offset);
    }

    [Fact] public void Row_puts_the_cursor_at_the_end_of_the_head_when_the_head_is_the_cursor_line()
    {
        var (text, offset) = InsertText.Row(new CandidateLines(["a = b", "  c = d"], 0, 5), 2);

        Assert.Equal("  a = b\n    c = d", text);
        Assert.Equal(7, offset);
    }

    [Fact] public void Row_clamps_the_cursor_to_the_line()
    {
        var (text, offset) = InsertText.Row(new CandidateLines(["a = b", "  c"], 1, 99), 2);
        Assert.Equal(text.Length, offset);

        (_, offset) = InsertText.Row(new CandidateLines(["a = b"], 5, -3), 2);
        Assert.Equal(2, offset);
    }

    [Fact] public void Row_without_lines_is_empty()
    {
        var (text, offset) = InsertText.Row(new CandidateLines([], 0, 0), 2);

        Assert.Equal(string.Empty, text);
        Assert.Equal(0, offset);
    }

    [Fact] public void Reindent_trims_a_single_line_at_the_start_of_a_line_and_keeps_it_in_the_middle()
    {
        Assert.Equal("effect = 1", InsertText.Reindent("    effect = 1", "  ", atLineStart: true));
        Assert.Equal("    effect = 1", InsertText.Reindent("    effect = 1", "  ", atLineStart: false));
    }

    [Fact] public void Reindent_moves_a_block_to_the_target_indent_and_keeps_the_relative_depth()
    {
        var result = InsertText.Reindent("  head\n    a = 1\n    b = 2", "  ", atLineStart: true);

        Assert.Equal("head\n    a = 1\n    b = 2", result);

        result = InsertText.Reindent("  head\n    a = 1\n    b = 2", "      ", atLineStart: true);
        Assert.Equal("head\n        a = 1\n        b = 2", result);
    }

    [Fact] public void Reindent_counts_tabs_as_single_indent_characters()
    {
        Assert.Equal("head\n  a = 1", InsertText.Reindent("\thead\n\ta = 1", "  ", atLineStart: true));

        // The base is counted in characters: the tab beyond it stays in the line.
        Assert.Equal("head\n  \ta = 1", InsertText.Reindent("\thead\n\t\ta = 1", "  ", atLineStart: true));
    }

    [Fact] public void Reindent_normalizes_line_endings()
    {
        Assert.Equal("a\n  b\n  c", InsertText.Reindent("a\r\nb\r\nc", "  ", atLineStart: false));
        Assert.Equal("a\n  b", InsertText.Reindent("a\rb", "  ", atLineStart: false));
    }

    [Fact] public void Reindent_keeps_an_empty_line_of_the_block_empty()
    {
        var result = InsertText.Reindent("  head\n\n    a = 1\n   \n    b = 2", "  ", atLineStart: true);

        Assert.Equal("head\n\n    a = 1\n\n    b = 2", result);
    }

    [Fact] public void Reindent_puts_the_rest_of_a_block_whose_first_line_has_no_indent_at_target_plus_its_own_indent()
    {
        var result = InsertText.Reindent("head\n    a = 1\n    b = 2", "  ", atLineStart: true);

        Assert.Equal("head\n      a = 1\n      b = 2", result);
    }

    // Enter behind a field line leaves a blank line with the indent of the field line (4); a copied row pasted there is a row, not field lines.
    [Fact] public void Reindent_puts_a_row_block_on_a_blank_field_line_at_row_indent_from_the_start_of_the_line()
    {
        Assert.Equal("  head\n    a = 1\n    b = 2", InsertText.Reindent("  head\n    a = 1\n    b = 2", "    ", atLineStart: true, targetIsBlank: true));
        Assert.Equal("  head\n    a = 1", InsertText.Reindent("head\n  a = 1", "    ", atLineStart: true, targetIsBlank: true));
    }

    [Fact] public void Reindent_keeps_the_target_indent_for_a_field_block_on_a_blank_line()
    {
        Assert.Equal("    a = 1\n      b = 2", InsertText.Reindent("    a = 1\n      b = 2", "    ", atLineStart: true, targetIsBlank: true));

        // On an empty line a copied section keeps its head at the start of the line.
        Assert.Equal("head\n  a = 1", InsertText.Reindent("head\n  a = 1", string.Empty, atLineStart: true, targetIsBlank: true));
    }

    [Fact] public void Reindent_on_a_line_with_text_or_of_a_single_line_is_unchanged_by_a_blank_target()
    {
        Assert.Equal("head\n      a = 1", InsertText.Reindent("  head\n    a = 1", "    ", atLineStart: true, targetIsBlank: false));
        Assert.Equal("effect = 1", InsertText.Reindent("    effect = 1", "    ", atLineStart: true, targetIsBlank: true));
    }

    private static Func<int, string?> Lines(params string[] lines) => number => number >= 1 && number <= lines.Length ? lines[number - 1] : null;

    [Fact] public void LastLineOfRow_walks_over_the_field_lines_of_the_row()
    {
        var lineAt = Lines("a", "  effect = 1", "    scope = p1", "    note = x", "  effect = 2", "    scope = p2");

        Assert.Equal(4, InsertText.LastLineOfRow(lineAt, 2));
        Assert.Equal(6, InsertText.LastLineOfRow(lineAt, 5));
        Assert.Equal(1, InsertText.LastLineOfRow(lineAt, 1));
    }

    [Fact] public void LastLineOfRow_skips_a_blank_line_between_field_lines_of_the_row()
    {
        var lineAt = Lines("a", "  effect = 1", "    scope = p1", "", "   ", "    note = x", "  effect = 2");

        Assert.Equal(6, InsertText.LastLineOfRow(lineAt, 2));
    }

    [Fact] public void LastLineOfRow_ends_before_a_blank_line_that_precedes_the_next_row_or_the_end()
    {
        var lineAt = Lines("a", "  effect = 1", "    scope = p1", "", "  effect = 2");
        Assert.Equal(3, InsertText.LastLineOfRow(lineAt, 2));

        lineAt = Lines("a", "  effect = 1", "    scope = p1", "", "");
        Assert.Equal(3, InsertText.LastLineOfRow(lineAt, 2));

        lineAt = Lines("a", "  effect = 1", "", "b");
        Assert.Equal(2, InsertText.LastLineOfRow(lineAt, 2));
    }
}
