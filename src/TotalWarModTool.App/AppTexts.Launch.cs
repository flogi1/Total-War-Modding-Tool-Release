using TotalWarModTool.Launch;

namespace TotalWarModTool.App;

// Texts of the game launch and the playsets window. The library returns enums; these texts turn them into words for the user.
// Every enum value has its own member so the locale check sees each key; LaunchOutcomeText and LaunchEntryProblemText only choose among them.
public sealed partial class AppTexts
{
    // Menu and buttons

    public string MenuTools => T("menu.tools", "Tools");

    public string LaunchStartGame => T("launch.start", "Start game");

    public string LaunchManagePlaysets => T("launch.managePlaysets", "Manage playsets");

    public string LaunchNoPlaysets => T("launch.menu.noPlaysets", "No playsets");

    public string LaunchOptionScriptLogging => T("launch.option.scriptLogging", "Script logging");

    public string LaunchOptionSkipIntroMovies => T("launch.option.skipIntroMovies", "Skip intro movies");

    public string LaunchPlaysetLabel(string name) => F("launch.playsetLabel", "Playset: {0}", name);

    public string LaunchNoPlayset => T("launch.noPlayset", "No playset");

    public string TilePlaysetsLabel => T("tile.playsets", "Playsets");

    public string TilePlaysetsTip => T("tile.playsets.tip", "Manage playsets for the game start");

    public string TileStartGameTip => T("tile.startGame.tip", "Start the game with the selected playset");

    public string LaunchMessageTitle => T("launch.messageTitle", "Start game");

    public string SettingsCategoryLaunch => T("settings.category.launch", "Game launch");

    // Reasons why the start is blocked (a running operation uses ProjectBusy)

    public string LaunchNoGame => T("launch.reason.noGame", "The game was not found, so it cannot be started.");

    public string LaunchNoLaunchProfile => T("launch.reason.noLaunchProfile", "The game profile does not say how to start this game.");

    public string LaunchNoPlaysetSelected => T("launch.reason.noPlayset", "Choose a playset first.");

    // Pre-check and plan

    public string LaunchSteamNotRunning => T("launch.steamNotRunning", "Steam is not running. Start Steam, then try again.");

    public string LaunchGameRunning => T("launch.gameRunning", "The game is already running.");

    public string LaunchMissingEntries(int count) =>
        F("launch.missingEntries", "{0} entries of the playset were not found. The game was not started:", count);

    public string LaunchProblemPackMissing(string name) => F("launch.problem.packMissing", "{0}: pack not found", name);

    public string LaunchProblemProjectMissing(string name) =>
        F("launch.problem.projectMissing", "{0}: project is not in the list or cannot be loaded", name);

    public string LaunchProblemNameUnusable(string name) =>
        F("launch.problem.nameUnusable", "{0}: this file name cannot be written into the mod list", name);

    // Operation

    public string OperationStartGame(string playsetName) => F("operation.startGame", "Start game with {0}", playsetName);

    public string LaunchBuildFailed(string projectName) => F("launch.buildFailed", "Building {0} failed. The game was not started.", projectName);

    public string LaunchStartPackFailed => T("launch.startPackFailed", "The start pack for the launch options could not be written. The game was not started.");

    public string LaunchCancelled => T("launch.cancelled", "The start was cancelled. Projects that were installed stay installed.");

    public string LaunchStarted(string playsetName) => F("launch.started", "Game started with {0}.", playsetName);

    public string LaunchFallbackModList => T("launch.fallbackModList", "used_mods.txt was locked, so the list was written as my_mods.txt.");

    /// <param name="detail">Technical detail of the outcome. Data, not a UI text.</param>
    public string LaunchOutcomeExecutableMissing(string detail) =>
        F("launch.outcome.executableMissing", "The game executable was not found: {0}", detail);

    /// <param name="detail">Technical detail of the outcome. Data, not a UI text.</param>
    public string LaunchOutcomeModListUnwritable(string detail) =>
        F("launch.outcome.modListUnwritable", "The mod list could not be written into the game folder: {0}", detail);

    /// <param name="detail">Technical detail of the outcome. Data, not a UI text.</param>
    public string LaunchOutcomeExitedEarly(string detail) => F("launch.outcome.exitedEarly", "The game closed immediately (exit code {0}).", detail);

    /// <param name="detail">Technical detail of the outcome. Data, not a UI text.</param>
    public string LaunchOutcomeStartFailed(string detail) => F("launch.outcome.startFailed", "The game could not be started: {0}", detail);

    // The check of the projects before the start: the question joins the parts for the projects with commas

    public string LaunchCheckFirstOne(string projectName) => F("launch.check.first.one", "1 finding in {0}", projectName);

    public string LaunchCheckFirstMany(int count, string projectName) => F("launch.check.first.many", "{0} findings in {1}", count, projectName);

    public string LaunchCheckNext(int count, string projectName) => F("launch.check.next", "{0} in {1}", count, projectName);

    public string LaunchCheckFound(string parts) => F("launch.check.found", "{0}.", parts);

    public string LaunchCheckRisk => T("launch.check.risk", "The game may crash while loading.");

    public string LaunchCheckShow => T("launch.check.show", "Show");

    public string LaunchCheckStartAnyway => T("launch.check.startAnyway", "Start anyway");

    public string LaunchCheckNotChecked => T("launch.check.notChecked", "The projects were not checked before the start.");

    public string LaunchCheckIncomplete(string sources) =>
        F("launch.check.incomplete", "References were not checked completely. Not readable: {0}", sources);

    // Playsets window (the arrows use ReorderMoveUp and ReorderMoveDown)

    public string PlaysetsTitle => T("playsets.title", "Playsets");

    public string PlaysetsNew => T("playsets.new", "New");

    public string PlaysetsCopy => T("playsets.copy", "Copy");

    public string PlaysetsRename => T("playsets.rename", "Rename");

    public string PlaysetsDelete => T("playsets.delete", "Delete");

    public string PlaysetsCopySuffix => T("playsets.copySuffix", " (copy)");

    public string PlaysetsDeleteConfirm(string name) => F("playsets.deleteConfirm", "Delete the playset \"{0}\"?", name);

    public string PlaysetsNameInvalid => T("playsets.nameInvalid", "The name must not be empty and may have at most 100 characters.");

    public string PlaysetsSearch => T("playsets.search", "Search");

    public string PlaysetsFilterWorkshop => T("playsets.filter.workshop", "Workshop");

    public string PlaysetsFilterData => T("playsets.filter.data", "Data folder");

    public string PlaysetsFilterProjects => T("playsets.filter.projects", "Projects");

    public string PlaysetsSortAlphabetically => T("playsets.sortAlphabetically", "Alphabetical");

    public string PlaysetsOriginWorkshop(string id) => F("playsets.origin.workshop", "Workshop {0}", id);

    public string PlaysetsOriginData => T("playsets.origin.data", "data");

    public string PlaysetsOriginProject => T("playsets.origin.project", "Project");

    public string PlaysetsMissing => T("playsets.missing", "Not found");

    public string PlaysetsEmpty => T("playsets.empty", "No playset yet. Create one with \"New\".");

    public string PlaysetsNoGame => T("playsets.noGame", "No game profile, so there are no playsets.");

    public string PlaysetsSelectedHint => T("playsets.selectedHint", "Double-click a playset to use it for the start.");

    public string PlaysetsProjectRow(string name, string packName) => F("playsets.projectRow", "{0} ({1})", name, packName);

    /// <summary>The text for a problem of a playset entry; empty for <see cref="LaunchEntryProblem.None"/>. <paramref name="name"/> is the entry name (data).</summary>
    public string LaunchEntryProblemText(LaunchEntryProblem problem, string name) => problem switch
    {
        LaunchEntryProblem.PackMissing => LaunchProblemPackMissing(name),
        LaunchEntryProblem.ProjectMissing => LaunchProblemProjectMissing(name),
        LaunchEntryProblem.NameUnusable => LaunchProblemNameUnusable(name),
        _ => string.Empty,
    };

    /// <summary>
    /// The text for the outcome of the start; empty for <see cref="LaunchOutcome.Started"/>. <paramref name="detail"/> is data of the library:
    /// the path, the error text or the exit code as text.
    /// </summary>
    public string LaunchOutcomeText(LaunchOutcome outcome, string? detail) => outcome switch
    {
        LaunchOutcome.ExecutableMissing => LaunchOutcomeExecutableMissing(detail ?? string.Empty),
        LaunchOutcome.ModListUnwritable => LaunchOutcomeModListUnwritable(detail ?? string.Empty),
        LaunchOutcome.ExitedEarly => LaunchOutcomeExitedEarly(detail ?? string.Empty),
        LaunchOutcome.StartFailed => LaunchOutcomeStartFailed(detail ?? string.Empty),
        _ => string.Empty,
    };
}
