using TotalWarModTool.Localization;
using TotalWarModTool.Updates;

namespace TotalWarModTool.App.Tests;

public class UpdateMessagesTests
{
    private static readonly UpdatePaths Paths = new(@"C:\Users\alice\updates", @"C:\Users\alice\Tool");

    private readonly AppTexts _texts = new(new UiText(Path.Combine(RepoRoot.Find(), "locales")));

    [Fact] public void Every_problem_has_its_own_text()
    {
        AssertOwnTexts(Enum.GetValues<UpdateCheckProblem>().Where(p => p != UpdateCheckProblem.None),
            p => UpdateMessages.Of(_texts, p, "503"));
        AssertOwnTexts(Enum.GetValues<UpdateProblem>().Where(p => p != UpdateProblem.None),
            p => UpdateMessages.Of(_texts, p, "disk full"));
        AssertOwnTexts(Enum.GetValues<InstallProblem>().Where(p => p != InstallProblem.None),
            p => UpdateMessages.Of(_texts, p, Paths));
        AssertOwnTexts(Enum.GetValues<UpdateStopReason>(), r => UpdateMessages.Of(_texts, r, Paths));
        AssertOwnTexts(Enum.GetValues<UpdateRunnerPhase>(), p => UpdateMessages.Of(_texts, p, 0));
    }

    [Fact] public void None_is_not_a_problem()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => UpdateMessages.Of(_texts, UpdateCheckProblem.None, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => UpdateMessages.Of(_texts, UpdateProblem.None, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => UpdateMessages.Of(_texts, InstallProblem.None, Paths));
    }

    [Fact] public void Folder_problems_name_their_folder()
    {
        Assert.Contains($"folder {Paths.InstallFolder}.", UpdateMessages.Of(_texts, InstallProblem.NotWritable, Paths));
        Assert.Contains(Paths.BackupFolder, UpdateMessages.Of(_texts, InstallProblem.IncompleteBackup, Paths));
        Assert.Contains($"folder {Paths.InstallFolder}.", UpdateMessages.Of(_texts, UpdateStopReason.NotWritable, Paths));
        Assert.Contains(Paths.BackupFolder, UpdateMessages.Of(_texts, UpdateStopReason.IncompleteBackup, Paths));
    }

    [Fact] public void A_missing_detail_shows_as_a_question_mark()
    {
        Assert.Contains("error ?.", UpdateMessages.Of(_texts, UpdateCheckProblem.HttpStatus, null));
        Assert.EndsWith(": ?", UpdateMessages.Of(_texts, UpdateProblem.FileError, null));
    }

    [Fact] public void Waiting_for_nobody_means_another_update()
    {
        Assert.Equal(_texts.UpdateApplyWaitingOther, UpdateMessages.Of(_texts, UpdateRunnerPhase.Waiting, 0));
        Assert.Contains("2", UpdateMessages.Of(_texts, UpdateRunnerPhase.Waiting, 2));
    }

    private static void AssertOwnTexts<T>(IEnumerable<T> values, Func<T, string> text)
    {
        var all = values.Select(text).ToList();
        Assert.All(all, t =>
        {
            Assert.False(string.IsNullOrWhiteSpace(t));
            Assert.DoesNotContain("{0}", t);
        });
        Assert.Equal(all.Count, all.Distinct().Count());
    }
}
