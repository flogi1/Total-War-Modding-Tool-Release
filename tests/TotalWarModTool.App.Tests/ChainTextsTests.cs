using TotalWarModTool.Localization;
using TotalWarModTool.Projects;

namespace TotalWarModTool.App.Tests;

public class ChainTextsTests
{
    private static string Locales => Path.Combine(RepoRoot.Find(), "locales");

    private static AppTexts NewTexts() => new(new UiText(Locales));

    [Fact] public void Every_step_and_status_has_a_text_and_the_locale_files_know_them()
    {
        var texts = NewTexts();
        foreach (var step in Enum.GetValues<ChainStep>())
            foreach (var status in Enum.GetValues<ChainStatus>())
                Assert.False(string.IsNullOrWhiteSpace(texts.ChainStepText(step, status)), $"{step}/{status}");
        Assert.Equal("● Apply", texts.ChainStepText(ChainStep.Apply, ChainStatus.Open));
        Assert.Equal("● Apply", texts.ChainStepText(ChainStep.Apply, ChainStatus.Stale));
        Assert.Equal("Saved ✓", texts.ChainStepText(ChainStep.Save, ChainStatus.Done));
        Assert.Equal("Built (older)", texts.ChainStepText(ChainStep.Build, ChainStatus.Stale));
        Assert.Equal("Install ?", texts.ChainStepText(ChainStep.Install, ChainStatus.Unknown));
    }

    [Fact] public void Reasons_fill_their_placeholders()
    {
        var texts = NewTexts();
        Assert.Equal("The game has your current state.", texts.ChainAllDone);
        Assert.Equal("Object tabs with text that is not applied yet: A, B", texts.ChainUnappliedTabs("A, B"));
        Assert.Equal("Tabs with unsaved changes: A", texts.ChainUnsavedTabs("A"));
        Assert.Equal("and 3 more", texts.ChainMoreTabs(3));
        Assert.Equal("No pack has been built yet (build\\my.pack is missing).", texts.ChainNoBuiltPack("my.pack"));
        Assert.Equal("The check took longer than 5 seconds and was stopped.", texts.ChainTimedOut(5));
        Assert.Equal("The built pack (a) differs from the installed one (b).", texts.ChainBuildChanged("a", "b"));
        Assert.Equal("12 bytes, noon", texts.ChainFingerprint(12, "noon"));
    }
}
