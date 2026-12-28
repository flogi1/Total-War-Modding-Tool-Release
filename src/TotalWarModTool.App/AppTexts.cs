using TotalWarModTool.Localization;

namespace TotalWarModTool.App;

/// <summary>The UI texts of the app shell: one property per text, each with its English inline fallback.</summary>
public sealed partial class AppTexts(UiText ui) : TextsBase(ui)
{
    /// <summary>Product name. Not translated.</summary>
    public const string AppName = "Total War Modding Tool";

    public string AppTitle => T("app.title", AppName);

    public string MenuSettings => T("menu.settings", "Settings");

    public string MenuOpenLogFolder => T("menu.help.openLogFolder", "Open log folder");

    public string ProgressCancel => T("progress.cancel", "Cancel");

    public string ProgressCancelling => T("progress.cancelling", "Cancelling");

    /// <summary>Count line of the progress window, e.g. "120 / 4000".</summary>
    public string ProgressCount(long done, long total) => F("progress.count", "{0} / {1}", done, total);

    /// <summary>Percent line of the progress window, e.g. "3 %".</summary>
    public string ProgressPercent(int percent) => F("progress.percent", "{0} %", percent);

    public string OperationFailedTitle => T("error.operationFailed.title", "Operation failed");

    /// <param name="operation">Title of the operation that failed.</param>
    /// <param name="reason">Message of the exception.</param>
    public string OperationFailedMessage(string operation, string reason) =>
        F("error.operationFailed.message", "\"{0}\" could not be completed: {1} The log contains details (Help, Open log folder).", operation, reason);

    public string CrashTitle => T("crash.title", "Unexpected error");

    public string CrashMessage => T("crash.message",
        "Total War Modding Tool ran into an unexpected error. You can keep working, but restarting the app is safer.");

    /// <summary>Shown instead of <see cref="CrashMessage"/> when the app cannot go on: a failure during start-up or a terminating exception.</summary>
    public string CrashFatalMessage => T("crash.fatalMessage",
        "Total War Modding Tool ran into an unexpected error and has to close. The log contains details.");

    public string CrashBackup => T("crash.backup", "Unsaved changes are backed up every 30 seconds.");

    public string CrashOpenLog => T("crash.openLog", "Open log");

    public string CrashCopyDetails => T("crash.copyDetails", "Copy details");

    public string CrashClose => T("crash.close", "Close");

    public string CrashReport => T("crash.report", "Report error");

    public string CrashReportToolTip => T("crash.report.toolTip",
        "Opens a prepared report on GitHub in your browser. You can change it before you send it. You need a GitHub account, and the report is public.");

    public string CrashExit => T("crash.exit", "Exit");

    public string CrashExitToolTip => T("crash.exit.toolTip", "Ends the app at once. Unsaved changes are lost.");

    public string CrashExitBackupToolTip =>
        T("crash.exit.backupToolTip", "Ends the app at once. Changes since the last backup are lost.");

    public string CrashExitBusy => T("crash.exit.busy", "An operation is still running. Ending the app now could leave files half written.");

    public string CrashCopyFailed => T("crash.copyFailed",
        "The details could not be copied, another program is using the clipboard. Try again, or select the text yourself.");

    public string CrashOpenLogFailed => T("crash.openLogFailed", "The log folder could not be opened.");

    /// <param name="address">Short enough to type.</param>
    public string CrashReportFailed(string address) =>
        F("crash.reportFailed", "The browser could not be opened. You can report the error here: {0}", address);

    public string SettingsTitle => T("settings.title", "Settings");

    public string SettingsCategoryGeneral => T("settings.category.general", "General");

    public string SettingsNotSavedNewer => T("settings.notSaved.newer",
        "Settings are not saved in this session: the settings file was written by a newer version of the app. Update the app.");

    public string SettingsNotSavedUnreadable => T("settings.notSaved.unreadable",
        "Settings are not saved in this session: the settings file could not be read. Close programs that use it, then restart the app.");

    public string SettingsNotSavedGameNewer => T("settings.notSaved.gameNewer",
        "The game folder and the selected playset are not saved in this session: their file was written by a newer version of the app. Update the app.");

    public string SettingsNotSavedGameUnreadable => T("settings.notSaved.gameUnreadable",
        "The game folder and the selected playset are not saved in this session: their file could not be read. Close programs that use it, then restart the app.");

    public string SettingsLanguage => T("settings.language", "Language");

    /// <param name="language">Code of the language; its file is named after it. Data, not a UI text.</param>
    public string SettingsLanguageInvalid(string language, long line, long position) => F("settings.language.invalid",
        "The language file {0}.json is not valid (line {1}, position {2}). English texts are shown instead. Fix the file, then restart the app.",
        language, line, position);

    /// <param name="language">Code of the language; its file is named after it. Data, not a UI text.</param>
    public string SettingsLanguageUnreadable(string language) => F("settings.language.unreadable",
        "The language file {0}.json could not be read. English texts are shown instead. Close programs that use the file, then restart the app.",
        language);

    /// <param name="path">Full path of the language file of the user. Data, not a UI text.</param>
    public string SettingsLanguageUserInvalid(string path, long line, long position) => F("settings.language.userInvalid",
        "Your language file {0} is not valid (line {1}, position {2}). The texts that come with the app are shown instead. Fix the file, then restart the app.",
        path, line, position);

    /// <param name="path">Full path of the language file of the user. Data, not a UI text.</param>
    public string SettingsLanguageUserUnreadable(string path) => F("settings.language.userUnreadable",
        "Your language file {0} could not be read. The texts that come with the app are shown instead. Close programs that use the file, then restart the app.",
        path);

    public string SettingsTheme => T("settings.theme", "Theme");

    public string SettingsThemeSystem => T("settings.theme.system", "Same as Windows");

    public string SettingsThemeLight => T("settings.theme.light", "Light");

    public string SettingsThemeDark => T("settings.theme.dark", "Dark");

    public string SettingsCategoryGame => T("settings.category.game", "Game");

    public string SettingsGamePath => T("settings.gamePath", "Game folder");

    public string SettingsGamePathBrowse => T("settings.gamePath.browse", "Choose folder");

    public string SettingsGamePathClear => T("settings.gamePath.clear", "Detect automatically");

    /// <param name="dataFolder">Name of the data folder the game profile expects. Data, not a UI text.</param>
    public string SettingsGamePathInvalid(string dataFolder) =>
        F("settings.gamePath.invalid", "This folder has no \"{0}\" folder. Choose the folder that contains it.", dataFolder);

    /// <param name="path">The install folder that was found. Data, not a UI text.</param>
    public string SettingsGamePathDetected(string path) => F("settings.gamePath.detected", "Detected automatically: {0}", path);

    public string SettingsGamePathNotDetected => T("settings.gamePath.notDetected", "The game was not found automatically. Choose the game folder.");

    public string SettingsNoGame => T("settings.noGame", "No game profile was found, so there is nothing to set here.");

    public string SettingsSchemaFolder => T("settings.schemaFolder", "Schema folder");

    public string SettingsSchemaFolderBrowse => T("settings.schemaFolder.browse", "Choose folder");

    public string SettingsSchemaFolderClear => T("settings.schemaFolder.clear", "Use the shipped schema");

    public string SettingsSchemaFolderMissing => T("settings.schemaFolder.missing", "This folder does not exist.");

    public string SettingsSchemaFolderHelp => T("settings.schemaFolder.help",
        "A folder with RPFM schema files, for example the schema folder of RPFM. A usable file from this folder is used instead of the shipped one.");

    /// <param name="source">Where the schema comes from, see <see cref="SchemaSourceText"/>.</param>
    public string SettingsSchemaStatus(string source) => F("settings.schemaStatus", "In use: {0}", source);

    /// <param name="source">Where the schema comes from, see <see cref="SchemaSourceText"/>.</param>
    /// <param name="fileName">Name of the schema file the profile expects. Data, not a UI text.</param>
    /// <param name="problem">The problem of the file in the schema folder, see <see cref="SchemaProblemText"/>.</param>
    public string SettingsSchemaStatusOverrideFailed(string source, string fileName, string problem) =>
        F("settings.schemaStatus.overrideFailed", "In use: {0}. The schema folder has no usable {1} ({2}).", source, fileName, problem);
}
