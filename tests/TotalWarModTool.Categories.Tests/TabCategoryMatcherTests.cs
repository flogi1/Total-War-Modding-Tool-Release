namespace TotalWarModTool.Categories.Tests;

public class TabCategoryMatcherTests
{
    private static List<TabCategory> Defaults() => TabCategoryDefaults.Create();

    [Theory, InlineData("db/units/a.tsv", "tables"), InlineData("DB/x.tsv", "tables"), InlineData("text/db/a.loc.tsv", "loc"), InlineData("script/a.lua", "other"), InlineData("", "other")]
    public void Defaults_match_project_paths_by_rule(string path, string expected) =>
        Assert.Equal(expected, TabCategoryMatcher.Match(Defaults(), FileOrigin.Project, path));

    [Fact] public void Vanilla_origin_wins_over_path_rules_and_objects_win_over_everything()
    {
        Assert.Equal("vanilla", TabCategoryMatcher.Match(Defaults(), FileOrigin.Vanilla, "db/units/a"));
        Assert.Equal("objects", TabCategoryMatcher.Match(Defaults(), FileOrigin.Project, "object:units"));
        var withoutObjects = Defaults().Where(c => c.Id != "objects").ToList();
        Assert.Equal("other", TabCategoryMatcher.Match(withoutObjects, FileOrigin.Project, "object:units"));
        var withoutVanilla = Defaults().Where(c => c.Id != "vanilla").ToList();
        Assert.Equal("tables", TabCategoryMatcher.Match(withoutVanilla, FileOrigin.Vanilla, "db/units/a"));
    }

    [Fact] public void The_first_matching_category_in_list_order_wins()
    {
        var custom = new TabCategory("c-1", "Buildings", "#FF0000", ["db/building*/**"]);
        var list = Defaults().ToList(); list.Insert(0, custom);
        Assert.Equal("c-1", TabCategoryMatcher.Match(list, FileOrigin.Project, "db/building_levels_tables/a.tsv"));
        Assert.Equal("tables", TabCategoryMatcher.Match(list, FileOrigin.Project, "db/units_tables/a.tsv"));
        list.Remove(custom); list.Insert(list.Count - 1, custom);
        Assert.Equal("tables", TabCategoryMatcher.Match(list, FileOrigin.Project, "db/building_levels_tables/a.tsv"));
    }

    [Fact] public void Backslashes_in_the_path_are_normalised() =>
        Assert.Equal("tables", TabCategoryMatcher.Match(Defaults(), FileOrigin.Project, "db\\units\\a.tsv"));

    [Theory, InlineData("db/*", "db/a.tsv", true), InlineData("db/*", "db/x/a.tsv", false), InlineData("db/**", "db/x/a.tsv", true), InlineData("**/*.loc.tsv", "text/db/a.loc.tsv", true),
     InlineData("db\\**", "db/a.tsv", true), InlineData("DB/**", "db/a.tsv", true), InlineData("db/?.tsv", "db/a.tsv", true), InlineData("db/?.tsv", "db/ab.tsv", false), InlineData("", "db/a.tsv", false)]
    public void Rules_use_star_double_star_and_question_mark(string rule, string path, bool expected) =>
        Assert.Equal(expected, TabCategoryMatcher.RuleMatches(rule, path));

    [Fact] public void Normalize_repairs_duplicates_names_colours_rules_and_the_fallback_with_notes()
    {
        var result = TabCategoryMatcher.Normalize([
            new("tables", "", "#12", ["db/**", " DB\\** ", ""]), new("tables", "Again", "#FF0000", []), new("", "x", "#FF0000", []), new("c-1", "Mine", "#ABCDEF", ["a/*"])]);
        Assert.Equal(["tables", "c-1", "other"], result.Categories.Select(c => c.Id));
        Assert.Equal(("tables", "#808080", "db/**"), (result.Categories[0].Name, result.Categories[0].ColorHex, string.Join("|", result.Categories[0].Rules)));
        Assert.Equal(5, result.Notes.Count);                       // empty name, invalid colour, duplicate id, empty id, missing other
    }

    [Fact] public void Normalize_of_null_is_the_default_list_and_other_never_keeps_rules()
    {
        var defaults = TabCategoryMatcher.Normalize(null);
        Assert.Equal(("tables,loc,objects,vanilla,other", 0), (string.Join(",", defaults.Categories.Select(c => c.Id)), defaults.Notes.Count));

        var result = TabCategoryMatcher.Normalize([new("other", "Rest", "#112233", ["x/**"]), new("c-1", "Mine", "#ABCDEF", [])]);
        Assert.Equal(["c-1", "other"], result.Categories.Select(c => c.Id));
        Assert.Equal(("Rest", 0, 0), (result.Categories[1].Name, result.Categories[1].Rules.Count, result.Notes.Count));
    }

    [Fact] public void Normalize_does_not_mutate_its_input()
    {
        var input = new TabCategory("tables", "", "#12", [" db/** "]);
        TabCategoryMatcher.Normalize([input]);
        Assert.Equal(("", "#12", " db/** "), (input.Name, input.ColorHex, input.Rules[0]));
    }

    [Theory, InlineData("#1E90FF", true), InlineData("#1e90ff", true), InlineData("1E90FF", false), InlineData("#1E90F", false), InlineData("#1E90FG", false), InlineData(null, false)]
    public void IsValidHex_accepts_only_hash_and_six_hex_digits(string? hex, bool expected) =>
        Assert.Equal(expected, TabCategoryMatcher.IsValidHex(hex));

    [Fact] public void ParseRules_gives_one_cleaned_rule_per_line() =>
        Assert.Equal(["db/**", "text/*"], TabCategoryMatcher.ParseRules(" db/** \r\n\r\nDB\\**\ntext\\*\n"));
}
