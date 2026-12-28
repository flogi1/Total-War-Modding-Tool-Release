using TotalWarModTool.App.Shell;
using TotalWarModTool.Launch;
using TotalWarModTool.Localization;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App.Tests;

public class LaunchTextsTests
{
    private static AppTexts NewTexts() => new(new UiText(Path.Combine(RepoRoot.Find(), "locales")));

    [Fact] public void Every_launch_outcome_and_entry_problem_has_a_text()
    {
        var texts = NewTexts();
        Assert.Equal(string.Empty, texts.LaunchOutcomeText(LaunchOutcome.Started, null));
        Assert.All(Enum.GetValues<LaunchOutcome>().Where(outcome => outcome != LaunchOutcome.Started),
            outcome => Assert.False(string.IsNullOrWhiteSpace(texts.LaunchOutcomeText(outcome, "detail")), outcome.ToString()));
        Assert.All(Enum.GetValues<LaunchEntryProblem>().Where(problem => problem != LaunchEntryProblem.None),
            problem => Assert.Contains("name", texts.LaunchEntryProblemText(problem, "name"), StringComparison.Ordinal));
    }

    [Fact] public void StartGame_has_label_tip_and_icon()
    {
        var texts = NewTexts();
        Assert.Equal(texts.LaunchStartGame, texts.ToolbarLabel(ToolbarItemIds.StartGame));
        Assert.Equal((texts.LaunchStartGame, texts.TileStartGameTip), (texts.TileLabel(TileIds.StartGame), texts.TileTip(TileIds.StartGame)));
        Assert.True(ToolIcons.Has(ToolbarItemIds.StartGame));
    }
}
