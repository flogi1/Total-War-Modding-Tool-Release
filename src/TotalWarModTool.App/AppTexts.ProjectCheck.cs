namespace TotalWarModTool.App;

// Texts of the check of the projects.
public sealed partial class AppTexts
{
    public string TileProjectCheckLabel => T("tile.projectCheck", "Check");

    public string TileProjectCheckTip => T("tile.projectCheck.tip", "Check your projects for missing references and empty required fields");

    public string MenuProjectCheck => T("menu.projectCheck", "Check projects");

    public string ProjectCheckOperation => T("projectCheck.operation", "Checking projects");

    public string ProjectCheckNoProject => T("projectCheck.noProject",
        "There is no project to check. Activate a project or choose a playset with a project.");

    public string ProjectCheckActivateProject(string name) => F("projectCheck.activateProject", "Activate the project “{0}” to show the row.", name);

    public string ProjectCheckProjectRemoved(string name) => F("projectCheck.projectRemoved", "The project “{0}” is no longer in the list.", name);

    public string ProjectCheckIgnoreProtected => T("projectCheck.ignore.protected",
        "The ignored findings of this project cannot be changed. Their file comes from a newer version of the tool or could not be read.");

    public string ProjectCheckTitle => T("projectCheck.title", "Project check");

    public string ProjectCheckRefresh => T("projectCheck.refresh", "Refresh");

    public string ProjectCheckCheckedPlayset(string time, string playset, int projects, int rows) =>
        F("projectCheck.checked.playset", "Checked {0}: playset “{1}”, projects: {2}, rows: {3}", time, playset, projects, rows);

    public string ProjectCheckCheckedNoPlayset(string time, int projects, int rows) =>
        F("projectCheck.checked.noPlayset", "Checked {0}: no playset, projects: {1}, rows: {2}", time, projects, rows);

    public string ProjectCheckSavedOnly => T("projectCheck.savedOnly", "Text that is not applied or not saved is not checked.");

    public string ProjectCheckStale => T("projectCheck.stale", "Changed since the check. Choose “Refresh”.");

    public string ProjectCheckRunCancelled => T("projectCheck.run.cancelled", "The last check was cancelled.");

    public string ProjectCheckRunFailed => T("projectCheck.run.failed", "The last check failed. The log has the details.");

    public string ProjectCheckMissing => T("projectCheck.missing", "Not found and left out of the check. This can cause findings:");

    public string ProjectCheckProjectCounts(string name, int open, int ignored) =>
        F("projectCheck.project.counts", "{0}: {1} open, {2} ignored", name, open, ignored);

    public string ProjectCheckProjectHintsOnly(string name) => F("projectCheck.project.hintsOnly", "{0}: hints only", name);

    public string ProjectCheckProjectNone(string name) =>
        F("projectCheck.project.none", "{0}: no findings. References and required fields were checked.", name);

    public string ProjectCheckProjectNoRows(string name) => F("projectCheck.project.noRows", "{0}: no rows to check", name);

    public string ProjectCheckHints => T("projectCheck.hints", "Hints");

    public string ProjectCheckIgnore => T("projectCheck.ignore", "Ignore");

    public string ProjectCheckUnignore => T("projectCheck.unignore", "Stop ignoring");

    public string ProjectCheckIgnoreNotSaved => T("projectCheck.ignore.notSaved",
        "This could not be saved. It applies until you close the tool. The log has the details.");

    public string ProjectCheckJumpNoKey => T("projectCheck.jump.noKey",
        "The file is open. The table has no key, so the row cannot be selected.");
}
