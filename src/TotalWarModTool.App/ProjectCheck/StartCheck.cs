using System.Threading.Tasks;
using TotalWarModTool.Launch;
using TotalWarModTool.ProjectCheck;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App;

/// <summary>The check before the start: runs it, asks about open alerts and words the note for the start message.</summary>
/// <param name="showWindow">Opens the window with the last result; it must not check again.</param>
internal sealed class StartCheck(ProjectCheckController controller, IProjectDialogs dialogs, Action showWindow, AppTexts texts)
{
    // As in the launch controller: a name, and the list of the sources that could not be read.
    private const int MaxNameChars = 100;
    private const int MaxSourcesChars = 300;

    public async Task<StartCheckResult> RunAsync(Playset playset, PackCatalogResult catalog)
    {
        switch (await controller.CheckForStartAsync(playset, catalog))
        {
            case ProjectCheckRun.Cancelled:
                return new StartCheckResult(StartCheckDecision.Cancelled);
            case ProjectCheckRun.Failed:
                return new StartCheckResult(StartCheckDecision.Start, texts.LaunchCheckNotChecked);
        }

        // Only after a finished run: a cancelled or failed one leaves the result of an earlier check in the snapshot.
        var result = controller.Snapshot!.Result!;
        if (Question(result) is { } question)
        {
            switch (dialogs.AskStartWithFindings(question))
            {
                case StartCheckAnswer.Show:
                    showWindow();
                    return new StartCheckResult(StartCheckDecision.Stop);
                case StartCheckAnswer.Cancel:
                    return new StartCheckResult(StartCheckDecision.Stop);
            }
        }

        return new StartCheckResult(StartCheckDecision.Start, IncompleteNote(result));
    }

    // Names every project with open alerts in the order of the result; null when there is none.
    private string? Question(ProjectCheckResult result)
    {
        var parts = new List<string>();
        foreach (var project in result.Projects)
        {
            var count = controller.OpenAlerts(project);
            if (count == 0)
            {
                continue;
            }

            var name = Shown(project.Project.Name, MaxNameChars);
            parts.Add(parts.Count > 0 ? texts.LaunchCheckNext(count, name)
                : count == 1 ? texts.LaunchCheckFirstOne(name)
                : texts.LaunchCheckFirstMany(count, name));
        }

        return parts.Count == 0 ? null : texts.LaunchCheckFound(string.Join(", ", parts)) + "\n" + texts.LaunchCheckRisk;
    }

    // One source can be behind several problems, one for each of its files.
    private string? IncompleteNote(ProjectCheckResult result) => result.UncertainBecause.Count == 0
        ? null
        : texts.LaunchCheckIncomplete(Shown(string.Join(", ", result.UncertainBecause.Select(problem => problem.Source.Name).Distinct()), MaxSourcesChars));

    private string Shown(string text, int maxChars) => DisplayText.Safe(text, maxChars, " (" + texts.TextShortened + ")");
}
