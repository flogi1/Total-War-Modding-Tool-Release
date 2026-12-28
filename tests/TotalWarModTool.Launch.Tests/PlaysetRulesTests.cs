namespace TotalWarModTool.Launch.Tests;

public class PlaysetRulesTests
{
    [Theory]
    [InlineData("", "empty")]
    [InlineData("   ", "empty")]
    public void CheckName_rejects_blank(string name, string word) => Assert.Contains(word, PlaysetRules.CheckName(name)!);

    [Theory]
    [InlineData("a\nb")]
    [InlineData("a\tb")]
    public void CheckName_rejects_control_characters(string name) => Assert.Contains("control", PlaysetRules.CheckName(name)!);

    [Fact]
    public void CheckName_rejects_101_chars_and_accepts_100()
    {
        Assert.Contains("too long", PlaysetRules.CheckName(new string('x', 101))!);
        Assert.Null(PlaysetRules.CheckName(new string('x', 100)));
    }

    [Fact]
    public void CheckName_measures_the_trimmed_name()
    {
        Assert.Null(PlaysetRules.CheckName("  " + new string('x', 100) + "  "));
    }

    [Fact]
    public void CheckName_accepts_a_normal_name() => Assert.Null(PlaysetRules.CheckName("My campaign"));

    [Fact]
    public void NewName_takes_the_first_free_number() => Assert.Equal("Playset 2", PlaysetRules.NewName(["Playset 1", "playset 3"]));

    [Fact]
    public void NewName_starts_at_one() => Assert.Equal("Playset 1", PlaysetRules.NewName([]));

    [Fact]
    public void NewName_ignores_case_when_looking_for_a_free_number() => Assert.Equal("Playset 3", PlaysetRules.NewName(["PLAYSET 1", "playset 2"]));

    [Fact]
    public void CopyName_appends_the_suffix() => Assert.Equal("Test (copy)", PlaysetRules.CopyName("Test", " (copy)"));

    [Fact]
    public void CopyName_appends_the_suffix_and_keeps_the_limit()
    {
        var copy = PlaysetRules.CopyName(new string('x', 100), " (copy)");

        Assert.Equal(100, copy.Length);
        Assert.EndsWith(" (copy)", copy);
    }
}
