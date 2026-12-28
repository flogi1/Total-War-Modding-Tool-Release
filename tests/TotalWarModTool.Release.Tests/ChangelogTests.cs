using System.Globalization;
using TotalWarModTool.Updates;

namespace TotalWarModTool.Release.Tests;

public class ChangelogTests
{
    private const string Older = "v0.3.0 (25.09.2026)\r\nNew\r\n- old feature\r\n";

    private const string Block = "Unreleased\r\nNew\r\n- a\r\nChanged\r\nFixed\r\n- b\r\n  more\r\n";

    private static readonly string Sample = Block + "\r\n" + Older;

    private static readonly AppVersion V040 = new(0, 4, 0);

    [Fact]
    public void Unreleased_block_stops_at_the_first_version()
    {
        var block = Changelog.UnreleasedBlock(Sample);

        Assert.Equal(Block, block);
        Assert.DoesNotContain("v0.3.0", block);
        Assert.Equal(Changelog.EmptyUnreleased, Changelog.UnreleasedBlock(Changelog.EmptyUnreleased));
    }

    [Fact]
    public void Problems_for_missing_head_unknown_group_entry_outside_group_and_empty()
    {
        Assert.Contains(Changelog.Problems("New\r\n- a\r\n", Sample, V040), p => p.Contains("Unreleased"));
        Assert.Contains(Changelog.Problems("Unreleased\r\nRemoved\r\n- a\r\n", Sample, V040), p => p.Contains("Removed"));
        Assert.Contains(Changelog.Problems("Unreleased\r\n- x\r\nNew\r\n- a\r\n", Sample, V040), p => p.Contains("außerhalb"));
        Assert.Contains(Changelog.Problems(Changelog.EmptyUnreleased, Sample, V040), p => p.Contains("keinen Eintrag"));
        Assert.Empty(Changelog.Problems(Block, Sample, V040));
    }

    [Theory]
    [InlineData("Unreleased\r\nNew\r\n  lost\r\n- a\r\n")]
    [InlineData("Unreleased\r\nNew\r\n- a\r\nFixed\r\n  lost\r\n")]
    public void Problem_for_a_continuation_line_without_an_entry_above_it_in_its_group(string block)
    {
        Assert.Contains("lost", Assert.Single(Changelog.Problems(block, Sample, V040)));
    }

    [Fact]
    public void Problem_when_the_version_already_exists()
    {
        var file = Block + "\r\nv0.4.0 (01.01.2026)\r\nFixed\r\n- c\r\n";

        Assert.Contains(Changelog.Problems(Block, file, V040), p => p.Contains("0.4.0"));
    }

    [Fact]
    public void Release_turns_unreleased_into_the_version_and_drops_empty_groups()
    {
        var released = Changelog.Release(Sample, Block, V040, new DateOnly(2026, 9, 27));

        Assert.Equal(
            Changelog.EmptyUnreleased + "\r\nv0.4.0 (27.09.2026)\r\nNew\r\n- a\r\nFixed\r\n- b\r\n  more\r\n\r\n" + Older,
            released);
    }

    [Fact]
    public void Release_date_does_not_depend_on_the_culture()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            // Thai uses the Buddhist calendar, so a culture dependent format would print another year.
            CultureInfo.CurrentCulture = new CultureInfo("th-TH");

            var released = Changelog.Release(Sample, Block, V040, new DateOnly(2026, 9, 27));

            Assert.Contains("v0.4.0 (27.09.2026)\r\n", released);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void Release_normalizes_line_endings_and_trailing_space()
    {
        var messy = "Unreleased\nNew  \r\n- a \t\n\n\n- c\r\nChanged\nFixed\t\n- b\n";

        var released = Changelog.Release(Sample, messy, V040, new DateOnly(2026, 9, 27));

        Assert.DoesNotMatch("(?<!\r)\n", released);
        Assert.DoesNotMatch("[ \t]\r\n", released);
        Assert.Contains("v0.4.0 (27.09.2026)\r\nNew\r\n- a\r\n- c\r\nFixed\r\n- b\r\n\r\nv0.3.0", released);
    }

    [Fact]
    public void Notes_for_returns_only_that_version()
    {
        var released = Changelog.Release(Sample, Block, V040, new DateOnly(2026, 9, 27));

        Assert.Equal("New\r\n- a\r\nFixed\r\n- b\r\n  more\r\n", Changelog.NotesFor(released, V040));
        Assert.Equal("New\r\n- old feature\r\n", Changelog.NotesFor(released, new AppVersion(0, 3, 0)));
        Assert.Equal(string.Empty, Changelog.NotesFor(released, new AppVersion(9, 9, 9)));
    }

    [Fact]
    public void The_real_changelog_can_be_released()
    {
        var text = File.ReadAllText(new ReleasePaths(RepoRoot.Find()).Changelog);
        var block = Changelog.UnreleasedBlock(text);

        var problems = Changelog.Problems(block, text, new AppVersion(999, 0, 0));

        // Right after a release the block is empty, and the release run runs this test in exactly that state.
        if (block.Split('\n').Any(line => line.StartsWith("- ", StringComparison.Ordinal)))
        {
            Assert.Empty(problems);
        }
        else
        {
            Assert.Contains("keinen Eintrag", Assert.Single(problems));
        }
    }
}
