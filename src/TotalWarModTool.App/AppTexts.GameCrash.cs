using TotalWarModTool.GameCrash;

namespace TotalWarModTool.App;

// Texts of the crash report of the game: its entries in the tile bar and the menu "Tools", its resolving and its window.
public sealed partial class AppTexts
{
    public string TileCrashReportLabel => T("tile.crashReport", "Crash report");

    public string TileCrashReportTip => T("tile.crashReport.tip", "Show what the game reported at its last database crash");

    public string MenuCrashReport => T("menu.crashReport", "Crash report");

    public string GameCrashOperation => T("gameCrash.operation", "Resolving crash report");

    public string GameCrashTitle => T("gameCrash.title", "Crash report");

    public string GameCrashRefresh => T("gameCrash.refresh", "Refresh");

    public string GameCrashReportTime(string time) => F("gameCrash.reportTime", "Report of {0}", time);

    public string GameCrashCheckedAgainst(string order) => F("gameCrash.checkedAgainst", "Checked against: {0}", order);

    public string GameCrashReported => T("gameCrash.reported", "The game reports");

    public string GameCrashReportedPack => T("gameCrash.reported.pack", "Pack");

    public string GameCrashReportedTable => T("gameCrash.reported.table", "Table");

    public string GameCrashReportedRow => T("gameCrash.reported.row", "Row");

    public string GameCrashReportedProject(string pack, string project) => F("gameCrash.reported.project", "{0} (project “{1}”)", pack, project);

    public string GameCrashBadMods(string packs) => F("gameCrash.badMods", "Packs the game names: {0}", packs);

    public string GameCrashFindings => T("gameCrash.findings", "Findings");

    public string GameCrashNoFindings => T("gameCrash.noFindings", "Row found. The check finds nothing. References and required fields were checked.");

    public string GameCrashStateNoReport(string path) => F("gameCrash.state.noReport", "The game has not written a crash report. Expected at: {0}", path);

    public string GameCrashStateUnreadable =>
        T("gameCrash.state.unreadable", "The crash report cannot be read right now; another program may hold it. Choose “Refresh” to try again.");

    public string GameCrashStateTooLarge => T("gameCrash.state.tooLarge", "The file is too large to be a crash report.");

    public string GameCrashStateNotAReport => T("gameCrash.state.notAReport", "The file does not contain a crash report.");

    public string GameCrashStateNoRow => T("gameCrash.state.noRow", "The report names no row, so there is nothing to jump to.");

    public string GameCrashStatePackNotFound(string pack) =>
        F("gameCrash.state.packNotFound", "The pack {0} was not found: it belongs to no project and is neither in the data folder nor in the Workshop.", pack);

    public string GameCrashStateTableNotInSchema(string table) =>
        F("gameCrash.state.tableNotInSchema", "The schema does not know the table {0}. Check the schema folder in the settings.", table);

    public string GameCrashStateRowNotFoundProject =>
        T("gameCrash.state.rowNotFound.project", "The project no longer has this row. The error is probably fixed; build and install the project again.");

    public string GameCrashStateRowNotFoundPack => T("gameCrash.state.rowNotFound.pack", "The pack no longer has this row. The error is probably fixed.");

    public string GameCrashStateRowNotFoundUnsure => T("gameCrash.state.rowNotFound.unsure", "The row was not found. That does not mean the error is fixed.");

    public string GameCrashStateTableWithoutKey => T("gameCrash.state.tableWithoutKey", "The table has no key, so the row cannot be found.");

    public string GameCrashStateCancelled => T("gameCrash.state.cancelled", "Cancelled.");

    public string GameCrashStateFailed => T("gameCrash.state.failed", "Resolving failed. The log has the details.");

    public string GameCrashHintNewer => T("gameCrash.hint.newer", "There is a newer report. Choose “Refresh”.");

    public string GameCrashHintOutdated => T("gameCrash.hint.outdated", "The report is outdated: the pack was written again after it, or is gone.");

    public string GameCrashHintProjectChanged =>
        T("gameCrash.hint.projectChanged", "The report is about the installed pack. The current state of the project is checked.");

    public string GameCrashHintOtherProject(string project) =>
        F("gameCrash.hint.otherProject", "The pack belongs to project “{0}”, which is not active. Activate the project to edit the row.", project);

    public string GameCrashHintPackAdded => T("gameCrash.hint.packAdded", "The pack is not in the active mod list. It was added for this check.");

    public string GameCrashHintKeyUncertain => T("gameCrash.hint.keyUncertain", "The table has several key fields. Which row the game means is uncertain.");

    public string GameCrashHintOverridden(string source) => F("gameCrash.hint.overridden", "A later source overrides this row: {0}", source);

    public string GameCrashRawText => T("gameCrash.rawText", "Text of the report");

    /// <summary>
    /// Why there is no report to resolve; empty for <see cref="ReportReadStatus.Ok"/>. <paramref name="path"/> is where the report is
    /// expected.
    /// </summary>
    public string GameCrashReadStatusText(ReportReadStatus status, string path) => status switch
    {
        ReportReadStatus.Missing => GameCrashStateNoReport(path),
        ReportReadStatus.Unreadable => GameCrashStateUnreadable,
        ReportReadStatus.TooLarge => GameCrashStateTooLarge,
        ReportReadStatus.NotAReport => GameCrashStateNotAReport,
        _ => string.Empty,
    };
}
