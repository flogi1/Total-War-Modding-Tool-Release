namespace TotalWarModTool.App;

// Texts of the self-update and the changelog entry of the help menu. UpdateMessages picks the text for each reason of the update library.
public sealed partial class AppTexts
{
    public string MenuHelpCheckForUpdates => T("menu.help.checkForUpdates", "Check for updates");

    public string MenuHelpChangelog => T("menu.help.changelog", "Changelog");

    public string SettingsCheckForUpdatesAtStart => T("settings.checkForUpdatesAtStart", "Check for updates when the app starts");

    public string UpdateTitle => T("update.title", "Update");

    public string UpdateBarAvailable(string available, string installed) =>
        F("update.bar.available", "Version {0} is available (installed: {1}).", available, installed);

    public string UpdateBarApplied(string version) =>
        F("update.bar.applied", "Updated to version {0}.", version);

    public string UpdateBarCancelled(string version) =>
        F("update.bar.cancelled", "The update to version {0} was cancelled. Nothing was changed.", version);

    public string UpdateInstall => T("update.install", "Update now");

    public string UpdateReleasePage => T("update.releasePage", "Release page");

    public string UpdateBarSkip => T("update.bar.skip", "Skip this version");

    public string UpdateBarHide => T("update.bar.hide", "Hide this message");

    public string UpdateLater => T("update.later", "Later");

    public string UpdateClose => T("update.close", "Close");

    public string UpdateCheckRunning => T("update.check.running", "Checking for updates");

    public string UpdateCheckUpToDate(string version) =>
        F("update.check.upToDate", "You have the latest version ({0}).", version);

    public string UpdateCheckNoRelease => T("update.check.noRelease", "No published version was found.");

    public string UpdateCheckNetwork => T("update.check.network", "GitHub could not be reached. Check your internet connection and try again.");

    public string UpdateCheckStatus(string status) =>
        F("update.check.status", "GitHub answered with error {0}. Try again later.", status);

    public string UpdateCheckUnreadable => T("update.check.unreadable", "The answer from GitHub could not be read. Look for the new version on the release page.");

    public string UpdateDownloadTitle => T("update.download.title", "Downloading the update");

    public string UpdateDownloadMegabytes => T("update.download.megabytes", "Download in MB");

    public string UpdateDownloadUnpacking => T("update.download.unpacking", "Checking and unpacking");

    public string UpdateOfferPage(string reason) =>
        F("update.offerPage", "{0}\n\nYou can download the new version from the release page. Unpack it into a new, empty folder and copy your own files over.", reason);

    public string UpdateInstallNoInstallList => T("update.install.noInstallList", "This program folder does not come from a release package, so the app cannot update itself.");

    public string UpdateInstallElevated => T("update.install.elevated", "The app runs as administrator. For safety it only updates itself without administrator rights. Start it normally and try again.");

    public string UpdateInstallNotWritable(string folder) =>
        F("update.install.notWritable", "The app may not change its folder {0}. Move it to a folder of your user profile.", folder);

    public string UpdateInstallIncompleteBackup(string backupFolder) =>
        F("update.install.incompleteBackup", "An earlier update was interrupted. Its backup is in {0}.\n\nSafest: unpack the release into a new, empty folder and copy your own files over. Or check that this program is complete, take your own files out of the backup and delete that folder. After that, updates work again.", backupFolder);

    public string UpdateInstallAlreadyRunning => T("update.install.alreadyRunning", "An update of this program folder is already being prepared or installed. Finish it in the other window, or try again in a moment.");

    public string UpdateProblemNoSignedPackage => T("update.problem.noSignedPackage", "The release has no signed update package.");

    public string UpdateProblemBadSignature => T("update.problem.badSignature", "The signature of the update is not valid. The package may not come from the developer.");

    public string UpdateProblemInvalidManifest => T("update.problem.invalidManifest", "The description of the update package could not be read.");

    public string UpdateProblemTestPackage => T("update.problem.testPackage", "The release contains a test package, which is not meant for users.");

    public string UpdateProblemVersionMismatch => T("update.problem.versionMismatch", "The version of the package does not match the release.");

    public string UpdateProblemNotNewer => T("update.problem.notNewer", "The package is not newer than the installed version.");

    public string UpdateProblemProtocolTooNew => T("update.problem.protocolTooNew", "This version can only be installed by hand.");

    public string UpdateProblemAssetMissing => T("update.problem.assetMissing", "The update package is missing in the release.");

    public string UpdateProblemSizeMismatch => T("update.problem.sizeMismatch", "The update package has the wrong size.");

    public string UpdateProblemHashMismatch => T("update.problem.hashMismatch", "The checksum of the downloaded package is wrong.");

    public string UpdateProblemInvalidPackage => T("update.problem.invalidPackage", "The downloaded package is damaged or incomplete.");

    public string UpdateProblemFileError(string detail) =>
        F("update.problem.fileError", "A file could not be read or written: {0}", detail);

    public string UpdateProblemNetwork => T("update.problem.network", "The download failed. Check your internet connection and try again.");

    public string UpdateReadyMessage(string version) =>
        F("update.ready.message", "Version {0} is ready. The app closes, replaces its files and starts again. If something is not saved, you are asked first. Other windows of this program have to be closed too.", version);

    public string UpdateReadyRestart => T("update.ready.restart", "Restart now");

    public string UpdateLaunchFailed(string reason) =>
        F("update.launchFailed", "The update could not be started: {0}\n\nNothing was changed. Start the app again.", reason);

    public string UpdateStartFailed(string version, string reason, string logPath) =>
        F("update.start.failed", "The update to version {0} failed. The old version is running.\n\n{1}\n\nThe log contains details: {2}", version, reason, logPath);

    public string UpdateStartUnfinished(string version, string running, string logPath) =>
        F("update.start.unfinished", "The update to version {0} was not completed. Version {1} is running.\n\nA virus scanner may have blocked the update. The log contains details: {2}", version, running, logPath);

    public string UpdateReasonUnknown => T("update.reason.unknown", "The reason is not known.");

    public string UpdateReasonCancelled => T("update.reason.cancelled", "It was cancelled.");

    public string UpdateReasonForeignEntries => T("update.reason.foreignEntries", "The program folder contains a file of yours with the same name as a new one. Move it to another folder and try again.");

    public string UpdateReasonFileError => T("update.reason.fileError", "A file could not be replaced. Another program may be using it.");

    public string UpdateReasonStartFailed => T("update.reason.startFailed", "The new version could not be started.");

    public string UpdateReasonNoStartSignal => T("update.reason.noStartSignal", "The new version did not start properly.");

    public string UpdatePageFailed(string address) =>
        F("update.page.failed", "The page could not be opened. Its address is {0}", address);

    public string ChangelogFailed(string reason) =>
        F("changelog.failed", "The changelog could not be opened: {0}", reason);

    public string UpdateApplyTitle => T("update.apply.title", "Total War Modding Tool is being updated");

    public string UpdateApplyWaiting(int count) =>
        F("update.apply.waiting", "Waiting for open windows of the program: {0}. Please close them.", count);

    public string UpdateApplyWaitingOther => T("update.apply.waitingOther", "Waiting for another update to finish");

    public string UpdateApplySwapping => T("update.apply.swapping", "Replacing the files");

    public string UpdateApplyStarting => T("update.apply.starting", "Starting the new version");

    public string UpdateApplyChecking => T("update.apply.checking", "Waiting until the new version is ready");

    public string UpdateApplyRollingBack => T("update.apply.rollingBack", "The update failed, the old version is being restored");

    public string UpdateApplyKeepWaiting(int count) =>
        F("update.apply.keepWaiting", "Windows of the program are still open: {0}. The update waits until they are closed.", count);

    public string UpdateApplyKeepWaitingOther => T("update.apply.keepWaitingOther", "Another update of this program is still running.");

    public string UpdateApplyWait => T("update.apply.wait", "Keep waiting");

    public string UpdateApplyCancel => T("update.apply.cancel", "Cancel the update");

    public string UpdateApplyUnexpected(string logPath) =>
        F("update.apply.unexpected", "The update stopped because of an unexpected error. Nothing was changed. If the app does not start by itself, start it by hand.\n\nThe log contains details: {0}", logPath);

    public string UpdateApplyInvalidCall => T("update.apply.invalidCall", "The update was started with invalid parameters. Nothing was changed. Start the app by hand.");

    public string UpdateApplyOldInBackup(string backupFolder, string logPath) =>
        F("update.apply.oldInBackup", "The old version could not be restored completely. Parts of it are in {0}. Do not delete that folder.\n\nUnpack the release into a new, empty folder and copy your own files over. Settings and projects are not in the program folder.\n\nThe log contains details: {1}", backupFolder, logPath);

    public string UpdateApplyNewInPlace(string folder, string logPath) =>
        F("update.apply.newInPlace", "The update could not be finished properly. Start the program by hand from {0}. If that does not work, unpack the release into a new, empty folder.\n\nThe log contains details: {1}", folder, logPath);
}
