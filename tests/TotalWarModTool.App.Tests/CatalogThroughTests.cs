using TotalWarModTool.Catalog;
using TotalWarModTool.Localization;
using TotalWarModTool.Objects;

namespace TotalWarModTool.App.Tests;

public class CatalogThroughTests
{
    private static readonly SectionKey EffectsSection = new(CaretSectionTests.LevelEffects, "level");
    private static readonly SectionKey LevelsSection = new(CaretSectionTests.Levels, "trait");

    // The view has level l1 with effect e1; the text adds level l2 with effect e2 and a blank line between the effects.
    private const string TwoLevels = """
        traits t1
          key = t1
          icon = ic

        trait_levels
          key = l1

          key = l2

        level_effects
          level = l1  effect = e1
            value = 8

          level = l2  effect = e2
            value = 9
        """;

    private static int LineOf(string text, string part) => text.Split('\n').ToList().FindIndex(line => line.Contains(part, StringComparison.Ordinal)) + 1;

    private static ThroughCaret? At(string text, int line, SectionKey? section = null, CategoryDefinition? category = null) =>
        CatalogThrough.At(text.ReplaceLineEndings("\n"), CaretSectionTests.TraitView(), category ?? CaretSectionTests.ThroughCategory,
            CaretSectionTests.ThroughGraph, section ?? EffectsSection, "effect", line);

    [Fact] public void An_ordinary_section_is_not_passed_through()
    {
        Assert.Null(At(TwoLevels, LineOf(TwoLevels, "key = l1"), LevelsSection));
        Assert.Null(At(TwoLevels, LineOf(TwoLevels, "effect = e1"), category: CaretSectionTests.ThroughCategory with { Sections = [] }));
    }

    [Fact] public void Parent_and_present_keys_follow_the_line()
    {
        var first = At(TwoLevels, LineOf(TwoLevels, "effect = e1"));
        var second = At(TwoLevels, LineOf(TwoLevels, "effect = e2"));

        Assert.NotNull(first);
        Assert.Equal((CaretSectionTests.LevelEffects, "level"), (first.Section.Table, first.Section.FieldName));
        Assert.Equal(("l1", "e1"), (first.Parent, Assert.Single(first.Present)));
        Assert.Equal(("l2", "e2"), (second!.Parent, Assert.Single(second.Present)));
    }

    [Fact] public void The_section_head_takes_the_first_parent_and_a_blank_line_the_row_above()
    {
        Assert.Equal("l1", At(TwoLevels, LineOf(TwoLevels, "level_effects"))!.Parent);
        Assert.Equal("l1", At(TwoLevels, LineOf(TwoLevels, "effect = e2") - 1)!.Parent);
    }

    [Fact] public void A_typed_level_the_block_does_not_have_stays_the_parent()
    {
        var text = TwoLevels.ReplaceLineEndings("\n") + "\n\n  level = l7  effect = ";

        var through = At(text, LineOf(text, "level = l7"));

        Assert.NotNull(through);
        Assert.Equal("l7", through.Parent);
        Assert.Empty(through.Present);
        Assert.True(through.UnknownParent);
    }

    [Fact] public void A_parent_row_of_the_text_and_a_missing_parent_are_not_unknown()
    {
        Assert.False(At(TwoLevels, LineOf(TwoLevels, "effect = e2"))!.UnknownParent);
        Assert.False(At("traits t1\n  icon = ic\n\nlevel_effects\n  level = l1  effect = e1\n", 5)!.UnknownParent);
    }

    [Fact] public void The_notice_names_the_parent_section_and_the_typed_value()
    {
        var texts = new AppTexts(new UiText(@"X:\none"));
        var titled = CaretSectionTests.ThroughCategory with
        {
            Sections = [CaretSectionTests.ThroughCategory.Sections[0] with { TitleKey = "section.levels" }, CaretSectionTests.ThroughCategory.Sections[1]],
        };
        var text = TwoLevels.ReplaceLineEndings("\n") + "\n\n  level = l7  effect = ";
        var unknown = At(text, LineOf(text, "level = l7"));

        Assert.Equal(texts.CatalogNoticeUnknownParent("<section.levels>", "l7"),
            CatalogThrough.UnknownParentNotice(unknown, titled, key => "<" + key + ">", texts));
        // Without a title the short name of the parent table stands in.
        Assert.Equal(texts.CatalogNoticeUnknownParent("trait_levels", "l7"),
            CatalogThrough.UnknownParentNotice(unknown, CaretSectionTests.ThroughCategory, key => key, texts));
    }

    [Fact] public void There_is_no_notice_for_a_parent_row_of_the_text_or_without_a_parent()
    {
        var texts = new AppTexts(new UiText(@"X:\none"));

        Assert.Null(CatalogThrough.UnknownParentNotice(null, CaretSectionTests.ThroughCategory, key => key, texts));
        Assert.Null(CatalogThrough.UnknownParentNotice(At(TwoLevels, LineOf(TwoLevels, "effect = e2")), CaretSectionTests.ThroughCategory, key => key, texts));
        Assert.Null(CatalogThrough.UnknownParentNotice(At("traits t1\n  icon = ic\n\nlevel_effects\n  level = l1  effect = e1\n", 5),
            CaretSectionTests.ThroughCategory, key => key, texts));
    }

    // Typing "l2" passes "l": no notice in the catalog on the way there. The suggestion window opens behind the level and still says it.
    [Fact] public void A_level_that_begins_a_parent_row_on_the_caret_line_is_being_typed_and_the_catalog_says_nothing_yet()
    {
        var texts = new AppTexts(new UiText(@"X:\none"));
        var text = TwoLevels.ReplaceLineEndings("\n") + "\n\n  level = l";
        var typing = At(text, text.Split('\n').Length);

        Assert.NotNull(typing);
        Assert.True(typing.UnknownParent);
        Assert.True(typing.ParentBeingTyped);
        Assert.True(typing.ParentEndsLine);
        Assert.Null(CatalogThrough.CatalogNotice(typing, CaretSectionTests.ThroughCategory, key => key, texts, null));
        Assert.NotNull(CatalogThrough.UnknownParentNotice(typing, CaretSectionTests.ThroughCategory, key => key, texts));
    }

    [Fact] public void A_level_is_not_being_typed_below_its_row_or_when_no_parent_row_begins_with_it()
    {
        var texts = new AppTexts(new UiText(@"X:\none"));
        var begun = TwoLevels.ReplaceLineEndings("\n") + "\n\n  level = l\n";
        var below = At(begun, begun.Split('\n').Length);
        var other = TwoLevels.ReplaceLineEndings("\n") + "\n\n  level = l7";
        var unknown = At(other, other.Split('\n').Length);

        Assert.True(below!.UnknownParent);
        Assert.False(below.ParentBeingTyped);
        Assert.NotNull(CatalogThrough.CatalogNotice(below, CaretSectionTests.ThroughCategory, key => key, texts, null));
        Assert.True(unknown!.UnknownParent);
        Assert.False(unknown.ParentBeingTyped);
        Assert.NotNull(CatalogThrough.CatalogNotice(unknown, CaretSectionTests.ThroughCategory, key => key, texts, null));
        // A parent row of the text is never being typed, and without a passed-through section there is nothing to say.
        Assert.False(At(TwoLevels, LineOf(TwoLevels, "effect = e2"))!.ParentBeingTyped);
        Assert.Null(CatalogThrough.CatalogNotice(null, CaretSectionTests.ThroughCategory, key => key, texts, null));
    }

    // Behind the level the user is done with it: once something follows it on its line the catalog says it, as the suggestion window does.
    // The editor reports no value field for the candidate value of a row head without field lines (CaretValue.At), so the text has to decide.
    [Fact] public void A_begun_level_is_said_once_something_follows_it_on_its_line_unless_the_caret_stands_in_it()
    {
        var texts = new AppTexts(new UiText(@"X:\none"));
        var text = TwoLevels.ReplaceLineEndings("\n") + "\n\n  level = l  effect = ";
        var line = text.Split('\n').Length;
        var begun = At(text, line);
        var lines = text.Split('\n');
        var reported = CaretValue.At(lines[^1], lines[^1].Length, new CaretPosition(line, EffectsSection, false),
            number => number >= 1 && number <= lines.Length ? lines[number - 1] : null, CaretSectionTests.TraitView(),
            CaretSectionTests.ThroughCategory, CaretSectionTests.ThroughGraph);

        Assert.True(begun!.ParentBeingTyped);
        Assert.False(begun.ParentEndsLine);
        Assert.Null(reported);
        Assert.Equal(texts.CatalogNoticeUnknownParent("trait_levels", "l"),
            CatalogThrough.CatalogNotice(begun, CaretSectionTests.ThroughCategory, key => key, texts, reported?.FieldName));
        Assert.Equal(texts.CatalogNoticeUnknownParent("trait_levels", "l"),
            CatalogThrough.CatalogNotice(begun, CaretSectionTests.ThroughCategory, key => key, texts, "effect"));
        // Back in the level (the caret rested there) the user is changing it: nothing is said on the way.
        Assert.Null(CatalogThrough.CatalogNotice(begun, CaretSectionTests.ThroughCategory, key => key, texts, "LEVEL"));
    }

    // The line that counts is the one the level stands on, not the head of its row.
    [Fact] public void A_level_on_a_field_line_is_being_typed_on_that_line_only()
    {
        var text = TwoLevels.ReplaceLineEndings("\n") + "\n\n  effect = e9\n    level = l";
        var last = text.Split('\n').Length;

        Assert.True(At(text, last)!.ParentBeingTyped);
        Assert.True(At(text, last - 1)!.UnknownParent);
        Assert.False(At(text, last - 1)!.ParentBeingTyped);
    }

    [Fact] public void A_level_in_another_case_is_unknown_and_a_row_without_a_level_takes_the_unknown_level_above()
    {
        var cased = TwoLevels.ReplaceLineEndings("\n") + "\n\n  level = L1  effect = ";
        var inherited = TwoLevels.ReplaceLineEndings("\n") + "\n\n  level = l7  effect = e9\n\n  effect = ";

        Assert.True(At(cased, cased.Split('\n').Length)!.UnknownParent);
        var below = At(inherited, inherited.Split('\n').Length);
        Assert.Equal("l7", below!.Parent);
        Assert.True(below.UnknownParent);
    }

    [Fact] public void The_notice_shows_a_control_character_of_the_typed_value_escaped()
    {
        var texts = new AppTexts(new UiText(@"X:\none"));
        var text = TwoLevels.ReplaceLineEndings("\n") + "\n\n  level = l\u00077  effect = ";

        var notice = CatalogThrough.UnknownParentNotice(At(text, text.Split('\n').Length), CaretSectionTests.ThroughCategory, key => key, texts);

        Assert.NotNull(notice);
        Assert.DoesNotContain('\u0007', notice);
        Assert.Contains("\\u0007", notice, StringComparison.Ordinal);
    }

    [Fact] public void Without_a_parent_row_there_is_no_parent_and_nothing_is_present()
    {
        const string text = "traits t1\n  icon = ic\n\nlevel_effects\n  level = l1  effect = e1\n";

        var through = At(text, 5);

        Assert.NotNull(through);
        Assert.Null(through.Parent);
        Assert.Empty(through.Present);
    }

    [Fact] public void A_text_with_errors_still_gives_an_answer()
    {
        var text = TwoLevels.ReplaceLineEndings("\n") + "\n  level = \n  level = l2  eff\n\nnothing_here\n  = = x\n";

        Assert.Equal("l2", At(text, LineOf(text, "effect = e2"))!.Parent);
        Assert.Equal("l2", At(text, LineOf(text, "l2  eff"))!.Parent);
        Assert.Null(At(string.Empty, 1)!.Parent);
    }

    // Text typed for a new row names no level: the row above it decides, as on an empty line.
    [Theory]
    [InlineData("  ")]
    [InlineData("  e_n")]
    [InlineData("    e_n")]
    public void Text_typed_on_a_new_line_takes_the_parent_above(string typed)
    {
        var text = TwoLevels.ReplaceLineEndings("\n") + "\n" + typed;

        Assert.Equal("l2", At(text, text.Split('\n').Length)!.Parent);
    }
}
